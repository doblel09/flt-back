namespace Flt.Application.Visits;

public sealed record GeoPoint(double Latitude, double Longitude);

/// <summary>Una ruta por carretera: metros y segundos de manejo.</summary>
public sealed record TravelRoute(decimal DistanceMeters, int DurationSeconds);

/// <summary>El servicio de rutas no respondió o no pudo medir la ruta.</summary>
public sealed class TravelProviderException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Distancia y tiempo por carretera entre dos puntos. Google Routes en producción; línea recta en desarrollo.</summary>
public interface ITravelTimeProvider
{
    /// <exception cref="TravelProviderException">No se pudo medir la ruta.</exception>
    Task<TravelRoute> GetRouteAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken);
}

public interface IVisitQuoteService
{
    Task<VisitQuoteDto> QuoteAsync(QuoteVisitRequest request, CancellationToken cancellationToken);
}
