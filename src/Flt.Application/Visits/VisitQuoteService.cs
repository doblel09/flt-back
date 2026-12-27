using System.Net;
using Flt.Application.Common;
using Flt.Application.Settings;
using Flt.Domain.Visits;

namespace Flt.Application.Visits;

public sealed class VisitQuoteService(ISettingsStore settings, IVisitRouteResolver routes) : IVisitQuoteService
{
    public async Task<VisitQuoteDto> QuoteAsync(QuoteVisitRequest request, CancellationToken cancellationToken)
    {
        var point = ParsePoint(request);
        var rates = await settings.GetRatesAsync(cancellationToken);
        var business = await settings.GetBusinessAsync(cancellationToken);

        // Sin punto de partida no se ofrecen visitas: no hay desde dónde medir.
        if (!rates.HasStartPoint) return ToDto(VisitQuote.NotAvailable(), rates.CoverageKm, null);

        // TAR-08 y TAR-09: la caché, el cupo y el fallo del servicio de rutas los resuelve IVisitRouteResolver.
        var lookup = await routes.ResolveDoorAsync(new GeoPoint(rates.StartLatitude!.Value, rates.StartLongitude!.Value), point, cancellationToken);
        if (lookup.LimitReached) return ToDto(VisitQuote.NotAvailable(), rates.CoverageKm, null, VisitQuoteDto.LimitReached, lookup.Limit);

        // TAR-06: sin ruta no es un error para el cliente: se guarda sin cita ni cobro.
        if (lookup.Route is not { } route) return ToDto(VisitQuote.NotAvailable(), rates.CoverageKm, null);

        var quote = VisitQuote.Calculate(route.DistanceMeters, rates.BaseFee, rates.PerKmFee, rates.CoverageKm);
        // El WhatsApp solo se ofrece fuera de la cobertura, y solo si el negocio lo escribió.
        // EQU-06 (021): una compra de equipos mide la distancia y la cobertura, pero no cobra ni muestra montos.
        if (request.IsForEquipment) quote = quote with { BaseFee = 0, DistanceFee = 0, Total = 0 };
        return ToDto(quote, rates.CoverageKm, quote.Status == VisitQuoteStatus.OutOfZone ? business.WhatsApp : null);
    }

    private static GeoPoint ParsePoint(QuoteVisitRequest request)
    {
        var (lat, lon) = (request.Latitude, request.Longitude);
        if (lat is null or double.NaN or double.PositiveInfinity or double.NegativeInfinity or < -90 or > 90
            || lon is null or double.NaN or double.PositiveInfinity or double.NegativeInfinity or < -180 or > 180)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidLocation, "Marca en el mapa el punto de la visita.");
        return new GeoPoint(lat.Value, lon.Value);
    }

    private static VisitQuoteDto ToDto(VisitQuote quote, int coverageKm, string? whatsApp, string? reason = null, int? limit = null)
        => new(quote.Status.ToString(), quote.DistanceKm, quote.BaseFee, quote.DistanceFee, quote.Total, coverageKm, whatsApp, reason, limit);
}
