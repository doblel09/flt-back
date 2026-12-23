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
