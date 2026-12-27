using System.Globalization;
using System.Net;
using Flt.Application.Availability;
using Flt.Application.Common;
using Flt.Application.Orders;
using Flt.Application.RateLimiting;
using Flt.Application.Settings;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Availability;
using Flt.Domain.Orders;
using Flt.Domain.Settings;
using Flt.Domain.Visits;

namespace Flt.Application.Agenda;

public sealed class AgendaService(
    IAgendaStore store, IAvailabilityStore availability, ISettingsStore settings, IVisitQuoteService quotes, IVisitRouteResolver routes,
    IEquipmentCart cart, IClock clock, IVisitorContext visitor, IVisitorAddressHasher addressHasher, RateLimitOptions limits) : IAgendaService
{
    private sealed record BusyTravel(int Start, int End, int TravelMinutes);

    private sealed record PlanDay(DateOnly Date, IReadOnlyList<int> Starts, IReadOnlyList<BusyTravel> Busy);

    // La fecha de hoy es la de Santo Domingo, no la de UTC.
    private DateOnly Today => DateOnly.FromDateTime(clock.SantoDomingoNow.DateTime);

    public async Task<SlotsDto> FindSlotsAsync(Area area, FindSlotsRequest request, CancellationToken cancellationToken)
    {
        var duration = await DurationAsync(request.Items, cancellationToken);
        var quote = await quotes.QuoteAsync(new QuoteVisitRequest(request.Latitude, request.Longitude), cancellationToken);
        if (quote.Status != nameof(VisitQuoteStatus.Covered)) return new SlotsDto(quote.Status, EmptyDays());

        var rates = await settings.GetRatesAsync(cancellationToken);
        var plan = await PlanAsync(area, new GeoPoint(request.Latitude!.Value, request.Longitude!.Value), rates, null, null, duration, cancellationToken);
        return plan is null ? new SlotsDto(nameof(VisitQuoteStatus.Unavailable), EmptyDays()) : new SlotsDto(quote.Status, ToDtos(plan, duration));
    }

    public async Task<HoldDto> HoldAsync(Area area, HoldSlotRequest request, CancellationToken cancellationToken)
    {
        var (date, minute) = ParseSlot(request.Date, request.Start);
        var duration = await DurationAsync(request.Items, cancellationToken);
        var point = new GeoPoint(request.Latitude!.Value, request.Longitude!.Value);
        var quote = await quotes.QuoteAsync(new QuoteVisitRequest(point.Latitude, point.Longitude), cancellationToken);
        if (quote.Status != nameof(VisitQuoteStatus.Covered)) throw Unavailable(EmptyDays());

        var rates = await settings.GetRatesAsync(cancellationToken);
        await using var scope = await store.BeginExclusiveAsync(area, cancellationToken);
        await store.DeleteExpiredHoldsAsync(area, clock.UtcNow.UtcDateTime, cancellationToken);

        // 028.9 (END-07): un visitante no acapara horas. Cambiar de hora (reemplazar su apartado) no suma.
        var visitorId = visitor.SessionId;
        if (await store.CountActiveHoldsAsync(area, visitorId, clock.UtcNow.UtcDateTime, request.ReplaceHoldId, cancellationToken) >= SlotPlanner.MaxHoldsPerVisitor)
            throw new ApiException(HttpStatusCode.TooManyRequests, ErrorCodes.HoldLimitReached,
                $"Ya tienes {SlotPlanner.MaxHoldsPerVisitor} horas apartadas. Termina tu solicitud con una de ellas o espera a que se libere una.");

        // 028.95 (APD-01): lo mismo por la dirección real, que no se evade borrando la cookie. Va dentro del candado del área: dos peticiones a la vez no pasan del tope.
        var addressHash = addressHasher.Hash(visitor.Ip);
        if (await store.CountActiveHoldsByAddressAsync(area, addressHash, clock.UtcNow.UtcDateTime, request.ReplaceHoldId, cancellationToken) >= limits.HoldsPerAddress)
            throw new ApiException(HttpStatusCode.TooManyRequests, ErrorCodes.HoldLimitReached,
                $"Ya tienes {SlotPlanner.MaxHoldsPerVisitor} horas apartadas. Termina tu solicitud con una de ellas o espera a que se libere una.");

        if (request.ReplaceHoldId is { } replaceId && await store.FindHoldAsync(replaceId, cancellationToken) is { } old)
            store.RemoveHold(old);

        var plan = await PlanAsync(area, point, rates, request.ReplaceHoldId, null, duration, cancellationToken);
        var day = plan?.FirstOrDefault(d => d.Date == date);
        if (plan is null || day is null || !day.Starts.Contains(minute)) throw Unavailable(plan is null ? EmptyDays() : ToDtos(plan, duration));

        var hold = SlotHold.Create(area, LocalTime.ToUtc(date, minute), LocalTime.ToUtc(date, minute + duration),
            point.Latitude, point.Longitude, TravelBefore(day, minute), clock.UtcNow.UtcDateTime, visitorId, addressHash);
        store.AddHold(hold);
        await SaveOrUnavailableAsync(plan, duration, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return new HoldDto(hold.Id, Format(date), Format(minute), Format(minute + duration), DateTime.SpecifyKind(hold.ExpiresAtUtc, DateTimeKind.Utc));
    }

    public async Task ReleaseHoldAsync(Guid holdId, CancellationToken cancellationToken)
    {
        // Liberar lo que no existe no es un error: la hora ya estaba libre y no hay por qué revelar qué apartados existen.
        if (await store.FindHoldAsync(holdId, cancellationToken) is not { } hold) return;
        store.RemoveHold(hold);
        await store.SaveAsync(cancellationToken);
    }

    public async Task<AppointmentDto> ConfirmHoldAsync(Guid holdId, Guid? orderId, CancellationToken cancellationToken, int? requiredMinutes = null, Func<CancellationToken, Task>? beforeSave = null)
    {
        var found = await store.FindHoldAsync(holdId, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.HoldNotFound, "No encontramos la hora apartada. Elige la hora de nuevo.");
        var area = found.Area;

        await using var scope = await store.BeginExclusiveAsync(area, cancellationToken);
        var hold = await store.FindHoldAsync(holdId, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.HoldNotFound, "No encontramos la hora apartada. Elige la hora de nuevo.");
        var now = clock.UtcNow.UtcDateTime;
        var (date, minute) = LocalTime.FromUtc(hold.StartUtc);
        var travelBefore = hold.TravelMinutesBefore;
        var point = new GeoPoint(hold.Latitude, hold.Longitude);
        var holdMinutes = (int)(hold.EndUtc - hold.StartUtc).TotalMinutes;

        // EQU-04: la hora apartada no cubre lo que dura la instalación.
        if (requiredMinutes is { } need && holdMinutes < need)
        {
            var rates = await settings.GetRatesAsync(cancellationToken);
            var longer = await PlanAsync(area, point, rates, hold.Id, null, need, cancellationToken);
            throw Unavailable(longer is null ? EmptyDays() : ToDtos(longer, need));
        }

        // Una orden que pide menos que el apartado ocupa solo lo que necesita.
        var minutes = requiredMinutes is { } required && required < holdMinutes ? required : holdMinutes;

        if (!hold.IsActive(now))
        {
            // BOT-07: el apartado venció; la hora sigue siendo del cliente solo si nadie la tomó y sigue publicada.
            var rates = await settings.GetRatesAsync(cancellationToken);
            store.RemoveHold(hold);
            var plan = await PlanAsync(area, point, rates, hold.Id, null, minutes, cancellationToken);
            var day = plan?.FirstOrDefault(d => d.Date == date);
            if (plan is null || day is null || !day.Starts.Contains(minute)) throw Unavailable(plan is null ? EmptyDays() : ToDtos(plan, minutes));
            travelBefore = TravelBefore(day, minute);
        }
        else
        {
            store.RemoveHold(hold);
        }

        var appointment = Appointment.Create(area, hold.StartUtc, hold.StartUtc.AddMinutes(minutes), hold.Latitude, hold.Longitude, travelBefore, now, orderId);
        store.AddAppointment(appointment);
        if (beforeSave is not null) await beforeSave(cancellationToken);
        await store.SaveAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return new AppointmentDto(appointment.Id, Format(date), Format(minute), Format(minute + minutes), appointment.Status.ToString());
    }

    public async Task<AppointmentDto> ProposeAsync(Guid orderId, string? date, string? start, CancellationToken cancellationToken)
    {
        var (day, minute) = ParseSlot(date, start);
        var found = await store.FindAppointmentByOrderAsync(orderId, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.NoAppointment, "Esta orden no tiene una cita.");

        await using var scope = await store.BeginExclusiveAsync(found.Area, cancellationToken);
        var appointment = await store.FindAppointmentByOrderAsync(orderId, cancellationToken);
        if (appointment is null || appointment.Status != AppointmentStatus.Pending)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "Solo se propone otra hora en una cita pendiente.");

        var rates = await settings.GetRatesAsync(cancellationToken);
        var point = new GeoPoint(appointment.Latitude, appointment.Longitude);
        // La otra hora dura lo mismo que la cita: 60 minutos en una visita, la instalación en una compra.
        var duration = (int)(appointment.EndUtc - appointment.StartUtc).TotalMinutes;
        var plan = await PlanAsync(appointment.Area, point, rates, null, appointment.Id, duration, cancellationToken);
        var planDay = plan?.FirstOrDefault(d => d.Date == day);
        var current = LocalTime.FromUtc(appointment.StartUtc);
        if (plan is null || planDay is null || !planDay.Starts.Contains(minute) || (current.Day == day && current.Minute == minute))
            throw Unavailable(plan is null ? EmptyDays() : ToDtos(plan, duration));

        var startUtc = LocalTime.ToUtc(day, minute);
        appointment.Propose(startUtc, LocalTime.ToUtc(day, minute + duration), TravelBefore(planDay, minute), clock.UtcNow.UtcDateTime);
        await SaveOrUnavailableAsync(plan, duration, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return new AppointmentDto(appointment.Id, Format(day), Format(minute), Format(minute + duration), appointment.Status.ToString());
    }

    public async Task<AgendaDto> GetAgendaAsync(Area area, string? from, CancellationToken cancellationToken)
    {
        var anyDay = Today;
        if (!string.IsNullOrWhiteSpace(from) && !DateOnly.TryParseExact(from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out anyDay))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Escribe una fecha válida, como 2026-03-10.", new { fields = new[] { "from" } });

        var monday = anyDay.AddDays(-(((int)anyDay.DayOfWeek + 6) % 7));
        var sunday = monday.AddDays(6);
        var rates = await settings.GetRatesAsync(cancellationToken);
        var blocks = await availability.ListAsync(area, monday, sunday, cancellationToken);
        var appointments = await store.ListActiveAppointmentsAsync(area, LocalTime.ToUtc(monday, 0), LocalTime.ToUtc(sunday.AddDays(1), 0), cancellationToken);

        var days = Enumerable.Range(0, 7).Select(i => monday.AddDays(i)).Select(date =>
        {
            var dayBlocks = blocks.Where(b => b.Date == date).OrderBy(b => b.Start).Select(b => new TimeBlockDto(Format(b.Start), Format(b.End))).ToList();
            var dayAppointments = appointments
                .Select(a => (Appointment: a, Local: LocalTime.FromUtc(a.StartUtc)))
                .Where(x => x.Local.Day == date)
                .Select(x => new AgendaAppointmentDto(
                    x.Appointment.Id, Format(x.Local.Minute), Format(x.Local.Minute + (int)(x.Appointment.EndUtc - x.Appointment.StartUtc).TotalMinutes),
                    x.Appointment.Status.ToString(), x.Appointment.TravelMinutesBefore is { } t ? t + rates.BufferMinutes : null))
                .ToList();
            return new AgendaDayDto(Format(date), dayBlocks.Count == 0, dayBlocks, dayAppointments);
        }).ToList();
        return new AgendaDto(Format(monday), Format(sunday), days);
    }

    /// <summary>
    /// Las horas posibles de cada día de la ventana para un punto (CIT-01 a CIT-03). Null si no se pudo medir un viaje:
    /// ofrecer una hora sin saber si se llega sería prometer lo que no se sabe.
    /// </summary>
    private async Task<IReadOnlyList<PlanDay>?> PlanAsync(Area area, GeoPoint point, ServiceRates rates, Guid? ignoreHoldId, Guid? ignoreAppointmentId, int durationMinutes, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var window = AvailabilityRules.Window(Today);
        var fromUtc = LocalTime.ToUtc(window[0], 0);
        var toUtc = LocalTime.ToUtc(window[^1].AddDays(1), 0);

        var blocks = await availability.ListAsync(area, window[0], window[^1], cancellationToken);
        var appointments = (await store.ListActiveAppointmentsAsync(area, fromUtc, toUtc, cancellationToken)).Where(a => a.Id != ignoreAppointmentId).ToList();
        var holds = (await store.ListActiveHoldsAsync(area, fromUtc, toUtc, now, cancellationToken)).Where(h => h.Id != ignoreHoldId);

        var busyByDay = appointments.Select(a => (a.StartUtc, a.EndUtc, a.Latitude, a.Longitude))
            .Concat(holds.Select(h => (h.StartUtc, h.EndUtc, h.Latitude, h.Longitude)))
            .Select(b => (Local: LocalTime.FromUtc(b.StartUtc), Minutes: (int)(b.EndUtc - b.StartUtc).TotalMinutes, b.Latitude, b.Longitude))
            .ToLookup(b => b.Local.Day);

        var travelMinutes = new Dictionary<(double, double), int>();
        var nowLocal = clock.SantoDomingoNow;
        var plan = new List<PlanDay>();
        foreach (var date in window)
        {
            var dayBlocks = blocks.Where(b => b.Date == date).Select(b => (Start: Minutes(b.Start), End: Minutes(b.End))).ToList();
            var busy = new List<BusyTravel>();
            if (dayBlocks.Count > 0) // sin horas publicadas no hay nada que ofrecer: no se gasta una consulta de rutas
            {
                foreach (var b in busyByDay[date])
                {
                    var key = (b.Latitude, b.Longitude);
                    if (!travelMinutes.TryGetValue(key, out var minutes))
                    {
                        // TAR-08: el viaje pasa por la caché. Si no se pudo medir no se ofrece una hora que no se sabe si se llega.
                        var route = await routes.GetTripAsync(new GeoPoint(b.Latitude, b.Longitude), point, cancellationToken);
                        if (route is null) return null;
                        minutes = (int)Math.Ceiling(route.DurationSeconds / 60.0);

                        travelMinutes[key] = minutes;
                    }

                    busy.Add(new BusyTravel(b.Local.Minute, b.Local.Minute + b.Minutes, minutes));
                }
            }

            int? earliest = date == DateOnly.FromDateTime(nowLocal.DateTime) ? nowLocal.Hour * 60 + nowLocal.Minute + 1 : null;
            var starts = SlotPlanner.Plan(dayBlocks, busy.Select(b => new BusyVisit(b.Start, b.End, b.TravelMinutes)).ToList(), rates.BufferMinutes, earliest, durationMinutes);
            plan.Add(new PlanDay(date, starts, busy));
        }

        return plan;
    }

    /// <summary>El viaje desde la visita anterior del mismo día; vacío si esta sería la primera.</summary>
    private static int? TravelBefore(PlanDay day, int startMinute)
        => day.Busy.Where(b => b.End <= startMinute).OrderByDescending(b => b.End).FirstOrDefault()?.TravelMinutes;

    private async Task<int> DurationAsync(CartLineDto[]? items, CancellationToken cancellationToken)
        => items is null ? SlotPlanner.VisitDurationMinutes : EquipmentOrderRules.InstallMinutes((await cart.ResolveAsync(items, cancellationToken)).Select(l => l.Facts));

    private async Task SaveOrUnavailableAsync(IReadOnlyList<PlanDay> plan, int durationMinutes, CancellationToken cancellationToken)
    {
        try
        {
            await store.SaveAsync(cancellationToken);
        }
        catch (DuplicateRecordException)
        {
            // Respaldo de CIT-05: el índice único detuvo a quien llegó segundo a la misma hora.
            throw Unavailable(ToDtos(plan, durationMinutes));
        }
    }

    private static ApiException Unavailable(IReadOnlyList<SlotDayDto> alternatives)
        => new(HttpStatusCode.Conflict, ErrorCodes.SlotUnavailable, "Esa hora ya no está disponible. Elige otra.", new { days = alternatives });

    private (DateOnly Date, int Minute) ParseSlot(string? date, string? start)
    {
        if (!DateOnly.TryParseExact(date?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            || !TimeOnly.TryParseExact(start?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidSlot, "Elige una fecha y una hora válidas.");
        return (day, Minutes(time));
    }

    private IReadOnlyList<SlotDayDto> EmptyDays() => AvailabilityRules.Window(Today).Select(d => new SlotDayDto(Format(d), [])).ToList();

    private static IReadOnlyList<SlotDayDto> ToDtos(IReadOnlyList<PlanDay> plan, int durationMinutes)
        => plan.Select(d => new SlotDayDto(Format(d.Date), d.Starts.Select(s => new SlotDto(Format(s), Format(s + durationMinutes))).ToList())).ToList();

    private static int Minutes(TimeOnly time) => time.Hour * 60 + time.Minute;

    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Format(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Format(int minute) => $"{minute / 60:00}:{minute % 60:00}";
}
