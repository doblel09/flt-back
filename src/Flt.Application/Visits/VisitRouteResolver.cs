using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Visits;

public sealed class VisitRouteResolver(
    ITravelTimeProvider travel, IRouteCache cache, IRouteQuota quota, IVisitorContext visitor, ILogger<VisitRouteResolver> logger) : IVisitRouteResolver
{
    /// <summary>La clave de un punto: latitud y longitud a 4 decimales (unos 11 m).</summary>
    public static string PointKey(GeoPoint point)
        => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(point.Latitude, 4):F4},{Math.Round(point.Longitude, 4):F4}");

    private static string PairKey(GeoPoint from, GeoPoint to) => $"{PointKey(from)}>{PointKey(to)}";

    public async Task<RouteLookup> ResolveDoorAsync(GeoPoint start, GeoPoint door, CancellationToken cancellationToken)
    {
        var key = PairKey(start, door);
        if (cache.TryGet(key, out var cached)) return new RouteLookup(cached);

        using var _ = await cache.LockAsync(key, cancellationToken);
        if (cache.TryGet(key, out cached)) return new RouteLookup(cached);

        // El equipo (panel) propone horas de órdenes viejas, cuya caché ya venció: no gasta ni se frena por el cupo de visitantes (TAR-09).
        // Sigue contando para el tope diario.
        var reservation = visitor.IsStaff ? new RouteQuotaReservation(true, null) : quota.TryReservePoint(visitor.SessionId, visitor.Ip, PointKey(door));
        if (!reservation.Granted) return new RouteLookup(null, true, reservation.Limit);

        if (!quota.TryReserveCall())
        {
            quota.Release(reservation);
            logger.LogWarning("Se alcanzó el tope diario de consultas al servicio de rutas (Travel:DailyLimit).");
            return new RouteLookup(null);
        }

        try
        {
            var route = await travel.GetRouteAsync(start, door, cancellationToken);
            cache.Set(key, route);
            return new RouteLookup(route);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // TAR-06 y TAR-09: no es un error para el cliente y no gasta su cupo.
            quota.Release(reservation);
            quota.ReleaseCall();
            logger.LogWarning(e, "No se pudo medir la distancia de la visita.");
            return new RouteLookup(null);
        }
        catch
        {
            quota.Release(reservation);
            quota.ReleaseCall();
            throw;
        }
    }

    public async Task<TravelRoute?> GetTripAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken)
    {
        var key = PairKey(from, to);
        if (cache.TryGet(key, out var cached)) return cached;

        using var _ = await cache.LockAsync(key, cancellationToken);
        if (cache.TryGet(key, out cached)) return cached;

        if (!quota.TryReserveCall())
        {
            logger.LogWarning("Se alcanzó el tope diario de consultas al servicio de rutas (Travel:DailyLimit).");
            return null;
        }

        try
        {
            var route = await travel.GetRouteAsync(from, to, cancellationToken);
            cache.Set(key, route);
            return route;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            quota.ReleaseCall();
            logger.LogWarning(e, "No se pudo medir el viaje entre visitas.");
            return null;
        }
        catch
        {
            quota.ReleaseCall();
            throw;
        }
    }
}
