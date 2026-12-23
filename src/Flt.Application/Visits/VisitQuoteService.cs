using System.Net;
using Flt.Application.Common;
using Flt.Application.Settings;
using Flt.Domain.Visits;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Visits;

public sealed class VisitQuoteService(ISettingsStore settings, ITravelTimeProvider travel, ILogger<VisitQuoteService> logger) : IVisitQuoteService
{
    public async Task<VisitQuoteDto> QuoteAsync(QuoteVisitRequest request, CancellationToken cancellationToken)
    {
        var point = ParsePoint(request);
        var rates = await settings.GetRatesAsync(cancellationToken);
        var business = await settings.GetBusinessAsync(cancellationToken);

        // Sin punto de partida no se ofrecen visitas: no hay desde dónde medir.
        if (!rates.HasStartPoint) return ToDto(VisitQuote.NotAvailable(), rates.CoverageKm, null);

        TravelRoute route;
        try
        {
            route = await travel.GetRouteAsync(new GeoPoint(rates.StartLatitude!.Value, rates.StartLongitude!.Value), point, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // TAR-06: el servicio de rutas puede fallar. No es un error para el cliente: se guarda sin cita ni cobro.
            logger.LogWarning(e, "No se pudo medir la distancia de la visita.");
            return ToDto(VisitQuote.NotAvailable(), rates.CoverageKm, null);
        }

        var quote = VisitQuote.Calculate(route.DistanceMeters, rates.BaseFee, rates.PerKmFee, rates.CoverageKm);
        // El WhatsApp solo se ofrece fuera de la cobertura, y solo si el negocio lo escribió.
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

    private static VisitQuoteDto ToDto(VisitQuote quote, int coverageKm, string? whatsApp)
        => new(quote.Status.ToString(), quote.DistanceKm, quote.BaseFee, quote.DistanceFee, quote.Total, coverageKm, whatsApp);
}
