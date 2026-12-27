namespace Flt.Application.Visits;

/// <summary>
/// Quién pide el cálculo: la sesión (cookie firmada de 24 h) y la dirección IP. Lo implementa la API, para que Application no conozca HTTP.
/// </summary>
public interface IVisitorContext
{
    /// <summary>El identificador de la sesión del visitante. Si no tiene, la API le emite uno (cookie HttpOnly) al pedirlo.</summary>
    string SessionId { get; }

    /// <summary>La dirección del visitante (CF-Connecting-IP solo si la conexión viene del túnel).</summary>
    string Ip { get; }

    /// <summary>Alguien del equipo con sesión iniciada (panel). Atiende muchas órdenes desde la misma IP: el cupo de visitantes no le aplica.</summary>
    bool IsStaff { get; }
}

/// <summary>Resultado de pedir cupo para calcular un punto.</summary>
public sealed record RouteQuotaReservation(bool Granted, int? Limit, string? SessionId = null, string? Ip = null, string? PointKey = null, bool AddedToSession = false, bool AddedToIp = false);

/// <summary>
/// TAR-09: cuántos puntos distintos puede calcular cada sesión y cada IP en la ventana (24 h), y el tope diario opcional de consultas.
/// Implementación en memoria, segura entre hilos. Un punto repetido no cuenta.
/// </summary>
public interface IRouteQuota
{
    /// <summary>Reserva un punto en la sesión y en la IP. Si alguno de los dos ya llegó a su límite, se niega y trae ese límite.</summary>
    RouteQuotaReservation TryReservePoint(string sessionId, string ip, string pointKey);

    /// <summary>Deshace una reserva (un fallo del servicio de rutas no gasta cupo).</summary>
    void Release(RouteQuotaReservation reservation);

    /// <summary>Cuenta una consulta contra el tope diario (<c>Travel:DailyLimit</c>); siempre true si no hay tope.</summary>
    bool TryReserveCall();

    void ReleaseCall();
}

/// <summary>Caché en memoria de rutas por par de puntos (24 h). No guarda nombres ni direcciones, solo coordenadas.</summary>
public interface IRouteCache
{
    bool TryGet(string key, out TravelRoute route);

    void Set(string key, TravelRoute route);

    /// <summary>Un solo cálculo a la vez por clave, para que dos peticiones del mismo punto no consulten dos veces.</summary>
    Task<IDisposable> LockAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Lo que se averiguó de la ruta del punto de partida a la puerta del cliente.</summary>
public sealed record RouteLookup(TravelRoute? Route, bool LimitReached = false, int? Limit = null);

/// <summary>
/// Único camino hacia el servicio de rutas: primero la caché; si no está, el cupo del visitante y la consulta.
/// Nunca reintenta. Un fallo (o la cuota agotada de Google) no gasta cupo.
/// </summary>
public interface IVisitRouteResolver
{
    /// <summary>La ruta del punto de partida a la puerta. Consume cupo del visitante solo si hay que consultar al servicio.</summary>
    Task<RouteLookup> ResolveDoorAsync(GeoPoint start, GeoPoint door, CancellationToken cancellationToken);

    /// <summary>El viaje entre dos puntos (visitas vecinas del calendario). Va por la caché; null si no se pudo medir.</summary>
    Task<TravelRoute?> GetTripAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken);
}
