using System.Collections.Concurrent;
using Flt.Application.Common;
using Flt.Application.Visits;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Visits;

/// <summary>TAR-08: rutas por par de puntos, en memoria y por la ventana de <c>Travel:Limits:WindowHours</c> (24 h). Solo coordenadas.</summary>
public sealed class InMemoryRouteCache(IOptions<TravelOptions> options, IClock clock) : IRouteCache
{
    private const int Stripes = 256;

    private readonly ConcurrentDictionary<string, (TravelRoute Route, DateTimeOffset ExpiresAt)> _routes = new();
    private readonly SemaphoreSlim[] _locks = Enumerable.Range(0, Stripes).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private long _sets;

    public bool TryGet(string key, out TravelRoute route)
    {
        if (_routes.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresAt > clock.UtcNow)
            {
                route = entry.Route;
                return true;
            }

            _routes.TryRemove(key, out _);
        }

        route = null!;
        return false;
    }

    public void Set(string key, TravelRoute route)
    {
        var now = clock.UtcNow;
        _routes[key] = (route, now + options.Value.Limits.Window);
        if (Interlocked.Increment(ref _sets) % 500 == 0)
            foreach (var expired in _routes.Where(e => e.Value.ExpiresAt <= now).Select(e => e.Key).ToList()) _routes.TryRemove(expired, out _);
    }

    public async Task<IDisposable> LockAsync(string key, CancellationToken cancellationToken)
    {
        var gate = _locks[(key.GetHashCode() & int.MaxValue) % Stripes];
        await gate.WaitAsync(cancellationToken);
        return new Releaser(gate);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
