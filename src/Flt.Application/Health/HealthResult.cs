namespace Flt.Application.Health;

public sealed record HealthResult(bool IsHealthy, HealthDto? Health);
