using System.Globalization;
using System.Net;
using Flt.Application.Agenda;
using Flt.Application.Common;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Availability;

namespace Flt.Application.Availability;

public sealed class AvailabilityService(IAvailabilityStore store, IAgendaStore agenda, IClock clock) : IAvailabilityService
{
    private static readonly string[] TimeFormats = ["HH:mm", "H:mm", "HH:mm:ss"];

    // La fecha de hoy es la de Santo Domingo, no la de UTC: a las 10 de la noche allá ya es mañana en UTC.
    private DateOnly Today => DateOnly.FromDateTime(clock.SantoDomingoNow.DateTime);

    public async Task<AvailabilityDto> GetAsync(Area area, CancellationToken cancellationToken, Guid? pickupPointId = null)
    {
        EnsureScope(area, pickupPointId);
        return await BuildAsync(area, cancellationToken, pickupPointId);
    }

    public async Task<AvailabilityDto> SetDayAsync(Area area, SetDayRequest request, CancellationToken cancellationToken, Guid? pickupPointId = null)
    {
        EnsureScope(area, pickupPointId);
        var date = ParseDate(request.Date, "date");
        EnsureInWindow(date);
        var blocks = ParseBlocks(request.Blocks);

        await ReplaceAsync(area, [date], blocks, pickupPointId, cancellationToken);
        await store.SaveAsync(cancellationToken);
        return await BuildAsync(area, cancellationToken, pickupPointId, await KeptAsync(area, [date], blocks, pickupPointId, cancellationToken));
    }

    public async Task<RangeResultDto> ApplyRangeAsync(Area area, ApplyRangeRequest request, CancellationToken cancellationToken, Guid? pickupPointId = null)
    {
        EnsureScope(area, pickupPointId);
        var (days, blocks) = request.Dates is not null ? ResolveDates(request) : ResolveRange(request);

        var existing = await store.ListAsync(area, days[0], days[^1], cancellationToken, pickupPointId);
        var newKey = Key(blocks);
        // Pide confirmar solo si algún día ya tiene horas distintas de las nuevas.
        var withHours = days.Count(day => existing.Any(b => b.Date == day) && Key(existing.Where(b => b.Date == day).Select(b => (b.Start, b.End))) != newKey);
        if (withHours > 0 && request.ConfirmReplace != true)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.ConfirmationRequired,
                $"Esto reemplaza las horas de {withHours} {(withHours == 1 ? "día" : "días")}. Confirma para continuar.",
                new { daysChanged = days.Count, daysWithHours = withHours });

        await ReplaceAsync(area, days, blocks, pickupPointId, cancellationToken);
        await store.SaveAsync(cancellationToken);
        return new RangeResultDto(days.Count, await BuildAsync(area, cancellationToken, pickupPointId, await KeptAsync(area, days, blocks, pickupPointId, cancellationToken)));
    }

    /// <summary>La forma antigua: los días de la semana elegidos entre dos fechas.</summary>
    private (IReadOnlyList<DateOnly> Days, IReadOnlyList<(TimeOnly Start, TimeOnly End)> Blocks) ResolveRange(ApplyRangeRequest request)
    {
        var from = ParseDate(request.From, "from");
        var to = ParseDate(request.To, "to");
        if (from > to)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRange, "La fecha final no puede ser anterior a la inicial.");
        EnsureInWindow(from);
        EnsureInWindow(to);

        var weekdays = request.Weekdays ?? [];
        if (weekdays.Count == 0 || weekdays.Any(d => d is < 0 or > 6))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRange, "Elige al menos un día de la semana.");

        var blocks = ParseBlocks(request.Blocks);
        var days = AvailabilityRules.DatesInRange(from, to, weekdays.Select(d => (DayOfWeek)d).ToHashSet());
        if (days.Count == 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRange, "Ningún día del rango cae en los días de la semana elegidos.");
        return (days, blocks);
    }

    /// <summary>DIS-06: fechas sueltas. No se mezclan con From, To ni Weekdays; sin fechas o repetidas se rechaza.</summary>
    private (IReadOnlyList<DateOnly> Days, IReadOnlyList<(TimeOnly Start, TimeOnly End)> Blocks) ResolveDates(ApplyRangeRequest request)
    {
        if (request.From is not null || request.To is not null || request.Weekdays is not null)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest,
                "Envía las fechas sueltas o un rango con días de la semana, no las dos cosas.", new { fields = new[] { "dates" } });
        if (request.Dates!.Count == 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRange, "Elige al menos un día.");

        var days = request.Dates.Select(d => ParseDate(d, "dates")).ToList();
        foreach (var day in days) EnsureInWindow(day);
        if (days.Distinct().Count() != days.Count)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRange, "Hay días repetidos. Revisa la selección.");

        return (days.Order().ToList(), ParseBlocks(request.Blocks));
    }

    private async Task ReplaceAsync(Area area, IReadOnlyList<DateOnly> days, IReadOnlyList<(TimeOnly Start, TimeOnly End)> blocks, Guid? pickupPointId, CancellationToken cancellationToken)
    {
        var existing = await store.ListAsync(area, days.Min(), days.Max(), cancellationToken, pickupPointId);
        store.Remove(existing.Where(b => days.Contains(b.Date)));
        foreach (var day in days)
            foreach (var (start, end) in blocks)
                store.Add(AvailabilityBlock.Create(area, day, start, end, pickupPointId));
    }

    private async Task<AvailabilityDto> BuildAsync(Area area, CancellationToken cancellationToken, Guid? pickupPointId, IReadOnlyList<KeptAppointmentDto>? kept = null)
    {
        var window = AvailabilityRules.Window(Today);
        var stored = await store.ListAsync(area, window[0], window[^1], cancellationToken, pickupPointId);
        var days = window.Select(day => new AvailabilityDayDto(
            Format(day),
            stored.Where(b => b.Date == day).OrderBy(b => b.Start).Select(b => new TimeBlockDto(Format(b.Start), Format(b.End))).ToList())).ToList();
        return new AvailabilityDto(Format(window[0]), Format(window[^1]), days, kept ?? []);
    }

    /// <summary>DIS-05: las citas activas de esos días que no caben en las horas nuevas. No se tocan: solo se avisan.</summary>
    private async Task<IReadOnlyList<KeptAppointmentDto>> KeptAsync(
        Area area, IReadOnlyList<DateOnly> days, IReadOnlyList<(TimeOnly Start, TimeOnly End)> blocks, Guid? pickupPointId, CancellationToken cancellationToken)
    {
        // Las recogidas no tienen citas que avisar: solo las visitas de intercomunicación.
        if (pickupPointId is not null) return [];
        var appointments = await agenda.ListActiveAppointmentsAsync(area, LocalTime.ToUtc(days.Min(), 0), LocalTime.ToUtc(days.Max().AddDays(1), 0), cancellationToken);
        var kept = new List<KeptAppointmentDto>();
        foreach (var a in appointments.OrderBy(a => a.StartUtc))
        {
            var (day, start) = LocalTime.FromUtc(a.StartUtc);
            var end = start + (int)(a.EndUtc - a.StartUtc).TotalMinutes;
            if (!days.Contains(day)) continue;
            var fits = blocks.Any(b => b.Start.Hour * 60 + b.Start.Minute <= start && end <= b.End.Hour * 60 + b.End.Minute);
            if (!fits) kept.Add(new KeptAppointmentDto(a.Id, Format(day), Format(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(start))), Format(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(end % 1440))), a.Status.ToString()));
        }

        return kept;
    }

    /// <summary>DIS-03: los bloques de electrónicos son de un punto y los de intercomunicación no.</summary>
    private static void EnsureScope(Area area, Guid? pickupPointId)
    {
        if (!AvailabilityBlock.IsValidScope(area, pickupPointId))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidPickupPoint,
                area == Area.Electronics ? "Las horas de electrónicos son de un punto de recogida. Elige uno." : "Las horas de intercomunicación no llevan punto de recogida.",
                new { fields = new[] { "pickupPointId" } });
    }

    private void EnsureInWindow(DateOnly date)
    {
        if (!AvailabilityRules.IsInWindow(date, Today))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.DateOutOfRange,
                $"Solo se pueden publicar horas de hoy a los próximos 13 días (hasta el {Format(AvailabilityRules.LastDay(Today))}).");
    }

    private static DateOnly ParseDate(string? text, string field)
    {
        if (DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
        throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Escribe una fecha válida, como 2026-03-10.", new { fields = new[] { field } });
    }

    private static IReadOnlyList<(TimeOnly Start, TimeOnly End)> ParseBlocks(IReadOnlyList<TimeBlockDto>? blocks)
    {
        var parsed = new List<(TimeOnly, TimeOnly)>();
        foreach (var block in blocks ?? [])
        {
            if (!TimeOnly.TryParseExact(block.Start?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !TimeOnly.TryParseExact(block.End?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidBlock, "Revisa las horas: usa el formato de 24 horas, como 08:00.");
            parsed.Add((start, end));
        }

        return AvailabilityRules.CheckBlocks(parsed) switch
        {
            BlockProblem.EndNotAfterStart => throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidEndTime, "La hora final debe ser mayor que la inicial."),
            BlockProblem.Overlap => throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.OverlappingBlocks, "Hay horas que se cruzan. Revisa los bloques."),
            _ => AvailabilityRules.Sorted(parsed),
        };
    }

    private static string Key(IEnumerable<(TimeOnly Start, TimeOnly End)> blocks)
        => string.Join(";", blocks.OrderBy(b => b.Start).Select(b => $"{b.Start:HH:mm}-{b.End:HH:mm}"));

    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}
