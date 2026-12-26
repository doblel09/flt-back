using System.Globalization;
using System.Net;
using Flt.Application.Availability;
using Flt.Application.Catalog;
using Flt.Application.Common;
using Flt.Application.Passwords;
using Flt.Application.Pickup;
using Flt.Domain;
using Flt.Domain.Availability;

namespace Flt.Application.Chatbot;

/// <summary>Un producto que el chatbot puede ofrecer. Sin existencia exacta y sin tarifa de distancia (EQU-06). <c>Usage</c> es <c>New</c> o <c>Used</c>.</summary>
public sealed record BotProductDto(
    Guid Id, string Area, string Name, string? Model, string? Brand, string? Category, decimal Price, string Usage, string? Condition, string? Description,
    string? WarrantyLabel, string? Warranty, string Url, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ApartmentCapacity = null);

/// <summary>Un día con horas publicadas. <c>Label</c> es «miércoles 11 de marzo». Nunca trae horas: se eligen en el enlace del cliente.</summary>
public sealed record BotDayDto(string Date, string Label);

/// <summary>BOR-11: los días de los próximos 14 en que se puede agendar. <c>Area</c> es Intercom o Electronics; <c>PickupPointId</c> solo en electrónicos.</summary>
public sealed record BotAvailableDaysDto(string Area, Guid? PickupPointId, IReadOnlyList<BotDayDto> Days);

/// <summary>Lo que el chatbot lee para armar un borrador (028.5). Solo datos públicos; reutiliza los servicios del catálogo, los puntos y la disponibilidad.</summary>
public interface IBotLookupService
{
    Task<IReadOnlyList<BotProductDto>> SearchCatalogAsync(string? area, string? query, CancellationToken cancellationToken);

    Task<IReadOnlyList<PublicPickupPointDto>> ListPickupPointsAsync(CancellationToken cancellationToken);

    Task<BotAvailableDaysDto> GetAvailableDaysAsync(string? area, string? pickupPointId, CancellationToken cancellationToken);
}

public sealed class BotLookupService(
    ICatalogService catalog, IPickupService pickup, IPickupStore pickupStore, IAvailabilityStore blocks, IClock clock, WebOptions web) : IBotLookupService
{
    /// <summary>Un tope para que la respuesta quepa en el modelo: con más coincidencias, se afina con <c>q</c>.</summary>
    public const int MaxProducts = 50;

    private static readonly string[] DayNames = ["domingo", "lunes", "martes", "miércoles", "jueves", "viernes", "sábado"];
    private static readonly string[] MonthNames = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    private DateOnly Today => DateOnly.FromDateTime(clock.SantoDomingoNow.DateTime);

    public async Task<IReadOnlyList<BotProductDto>> SearchCatalogAsync(string? area, string? query, CancellationToken cancellationToken)
    {
        var areas = string.IsNullOrWhiteSpace(area) ? [Area.Intercom, Area.Electronics] : new[] { ParseArea(area) };
        var result = new List<BotProductDto>();
        foreach (var a in areas)
        {
            var found = await catalog.SearchAsync(new ProductSearch(null, null, null, null, null, query, a.ToString()), cancellationToken);
            foreach (var summary in found.Where(p => p.Available).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var detail = await catalog.GetAsync(summary.Id, cancellationToken);
                // Un equipo sin minutos de instalación no se puede ordenar en un borrador (BOR-02): no se ofrece.
                if (a == Area.Intercom && detail.InstallMinutes <= 0) continue;
                result.Add(ToBotProduct(a, detail));
            }
        }

        return result.Take(MaxProducts).ToList();
    }

    public Task<IReadOnlyList<PublicPickupPointDto>> ListPickupPointsAsync(CancellationToken cancellationToken) => pickup.ListAvailableAsync(cancellationToken);

    public async Task<BotAvailableDaysDto> GetAvailableDaysAsync(string? area, string? pickupPointId, CancellationToken cancellationToken)
    {
        var parsed = ParseArea(area);
        var window = AvailabilityRules.Window(Today);

        if (parsed == Area.Intercom)
        {
            if (!string.IsNullOrWhiteSpace(pickupPointId))
                throw PointInvalid("La intercomunicación no usa punto de recogida: quita pickupPointId.");

            var now = TimeOnly.FromDateTime(clock.SantoDomingoNow.DateTime);
            var published = await blocks.ListAsync(Area.Intercom, window[0], window[^1], cancellationToken);
            // Hoy solo cuenta si queda algún bloque por terminar. Es el mismo criterio con que se acepta el día en un borrador.
            var days = published.Where(b => b.Date != window[0] || b.End > now).Select(b => b.Date).Distinct().Order().ToList();
            return new BotAvailableDaysDto("Intercom", null, days.Select(ToDay).ToList());
        }

        if (!Guid.TryParse(pickupPointId, out var pointId))
            throw PointInvalid("Falta el punto de recogida: manda pickupPointId con el id de GET /v1/bot/pickup-points.");

        var point = await pickupStore.FindPointAsync(pointId, cancellationToken);
        if (point is not { IsActive: true })
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.PickupPointNotFound, "Ese punto de recogida no existe o no está disponible.", new { fields = new[] { "pickupPointId" } });

        // Las horas libres de verdad (cupo y reservas), no solo las publicadas: un día lleno no se ofrece.
        var hours = await pickup.GetHoursAsync(pointId, cancellationToken);
        var open = hours.Days.Where(d => d.Slots.Count > 0).Select(d => DateOnly.ParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Order().ToList();
        return new BotAvailableDaysDto("Electronics", pointId, open.Select(ToDay).ToList());
    }

    private static Area ParseArea(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text) && !int.TryParse(text, out _) && Enum.TryParse<Area>(text.Trim(), true, out var area) && Enum.IsDefined(area))
            return area;
        throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "El área debe ser «intercom» (equipos de intercomunicación) o «electronics» (electrónicos).", new { fields = new[] { "area" } });
    }

    private static ApiException PointInvalid(string message)
        => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidPickupPoint, message, new { fields = new[] { "pickupPointId" } });

    private static BotDayDto ToDay(DateOnly day)
        => new(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), $"{DayNames[(int)day.DayOfWeek]} {day.Day} de {MonthNames[day.Month - 1]}");

    private BotProductDto ToBotProduct(Area area, ProductDetailDto detail) => new(
        detail.Id, area.ToString(), detail.Name, detail.Model, detail.BrandName, detail.CategoryName, detail.Price, detail.Usage ?? "New", detail.Condition,
        detail.Description, detail.WarrantyLabel, detail.Warranty, $"{web.Root}/{(area == Area.Intercom ? "equipos" : "electronicos")}/{detail.Id}", detail.ApartmentCapacity);
}
