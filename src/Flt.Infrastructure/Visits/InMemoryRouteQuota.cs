using Flt.Application.Common;
using Flt.Application.Visits;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Visits;

/// <summary>
/// TAR-09: el cupo de cálculos, en memoria (se pierde al reiniciar). Cada sesión y cada IP tienen su lista de puntos de la ventana;
/// un punto que ya está en la lista no cuenta de nuevo. Todo bajo un candado: dos peticiones a la vez no exceden el cupo.
/// </summary>
public sealed class InMemoryRouteQuota(IOptions<TravelOptions> options, IClock clock) : IRouteQuota
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _bySession = [];
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _byIp = [];
    private DateOnly _day;
    private int _callsToday;

    public RouteQuotaReservation TryReservePoint(string sessionId, string ip, string pointKey)
    {
        var limits = options.Value.Limits;
        lock (_gate)
        {
            var now = clock.UtcNow;
            var cutoff = now - limits.Window;
            Prune(_bySession, cutoff);
            Prune(_byIp, cutoff);

            var session = Entry(_bySession, sessionId);
            var address = Entry(_byIp, ip);
            var inSession = session.ContainsKey(pointKey);
            var inIp = address.ContainsKey(pointKey);

            if (!inSession && session.Count >= limits.PerSession) return new RouteQuotaReservation(false, limits.PerSession);
            if (!inIp && address.Count >= limits.PerIp) return new RouteQuotaReservation(false, limits.PerIp);

            if (!inSession) session[pointKey] = now;
            if (!inIp) address[pointKey] = now;
            return new RouteQuotaReservation(true, null, sessionId, ip, pointKey, !inSession, !inIp);
        }
    }

    public void Release(RouteQuotaReservation reservation)
    {
        if (!reservation.Granted) return;
        lock (_gate)
        {
            if (reservation.AddedToSession && _bySession.TryGetValue(reservation.SessionId!, out var session)) session.Remove(reservation.PointKey!);
            if (reservation.AddedToIp && _byIp.TryGetValue(reservation.Ip!, out var address)) address.Remove(reservation.PointKey!);
        }
    }

    public bool TryReserveCall()
    {
        if (options.Value.DailyLimit is not { } limit) return true;
        lock (_gate)
        {
            var today = DateOnly.FromDateTime(clock.SantoDomingoNow.DateTime);
            if (today != _day) (_day, _callsToday) = (today, 0);
            if (_callsToday >= limit) return false;
            _callsToday++;
            return true;
        }
    }

    public void ReleaseCall()
    {
        if (options.Value.DailyLimit is null) return;
        lock (_gate)
        {
            if (_callsToday > 0) _callsToday--;
        }
    }

    private static Dictionary<string, DateTimeOffset> Entry(Dictionary<string, Dictionary<string, DateTimeOffset>> map, string key)
    {
        if (!map.TryGetValue(key, out var points)) map[key] = points = [];
        return points;
    }

    private static void Prune(Dictionary<string, Dictionary<string, DateTimeOffset>> map, DateTimeOffset cutoff)
    {
        foreach (var (owner, points) in map.ToList())
        {
            foreach (var point in points.Where(p => p.Value <= cutoff).Select(p => p.Key).ToList()) points.Remove(point);
            if (points.Count == 0) map.Remove(owner);
        }
    }
}
