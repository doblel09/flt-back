using Flt.Application.Visits;

namespace Flt.Infrastructure.Visits;

/// <summary>
/// Distancia en línea recta (haversine) y 30 km/h. No es por carretera: sirve solo para desarrollo y el E2E,
/// donde no hay cuenta de Google. En producción se usa <see cref="GoogleRoutesTravelTimeProvider"/>.
/// </summary>
public sealed class StraightLineTravelTimeProvider : ITravelTimeProvider
{
    private const double EarthRadiusMeters = 6_371_000;
    private const double MetersPerSecond = 30 * 1000 / 3600.0;

    public Task<TravelRoute> GetRouteAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken)
    {
        var meters = Haversine(from, to);
        return Task.FromResult(new TravelRoute((decimal)Math.Round(meters), (int)Math.Round(meters / MetersPerSecond)));
    }

    public static double Haversine(GeoPoint a, GeoPoint b)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var dLat = Rad(b.Latitude - a.Latitude);
        var dLon = Rad(b.Longitude - a.Longitude);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(Rad(a.Latitude)) * Math.Cos(Rad(b.Latitude)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
