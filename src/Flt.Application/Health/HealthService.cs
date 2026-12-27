using Flt.Application.Common;

namespace Flt.Application.Health;

public interface IHealthService
{
    Task<HealthResult> GetAsync(CancellationToken cancellationToken);
}

public sealed class HealthService(IDatabaseProbe probe, IClock clock) : IHealthService
{
    public async Task<HealthResult> GetAsync(CancellationToken cancellationToken)
    {
        var available = await probe.IsAvailableAsync(cancellationToken);
        return available
            ? new HealthResult(true, new HealthDto("ok", clock.SantoDomingoNow))
            : new HealthResult(false, null);
    }
}

/// <summary>
/// 028.9 (END-09): la última respuesta de salud y cuándo se tomó, compartida por todas las peticiones. Con ella, llamar al estado mil veces
/// no hace mil consultas a la base: una cada <see cref="CachedHealthService.Lifetime"/>.
/// </summary>
public sealed class HealthCache
{
    internal SemaphoreSlim Gate { get; } = new(1, 1);
    internal HealthResult? Result { get; set; }
    internal DateTimeOffset TakenAt { get; set; }
}

/// <summary>Responde el estado de una caché de 5 segundos. Si la base cae, el 503 se ve en 5 segundos como máximo; al volver, igual.</summary>
public sealed class CachedHealthService(HealthService inner, HealthCache cache, IClock clock) : IHealthService
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    public async Task<HealthResult> GetAsync(CancellationToken cancellationToken)
    {
        if (TryFresh(out var fresh)) return fresh;

        await cache.Gate.WaitAsync(cancellationToken);
        try
        {
            if (TryFresh(out fresh)) return fresh; // otra petición ya la renovó mientras esperábamos

            var result = await inner.GetAsync(cancellationToken);
            cache.Result = result;
            cache.TakenAt = clock.UtcNow;
            return result;
        }
        finally
        {
            cache.Gate.Release();
        }
    }

    private bool TryFresh(out HealthResult result)
    {
        result = cache.Result!;
        return cache.Result is not null && clock.UtcNow - cache.TakenAt < Lifetime;
    }
}
