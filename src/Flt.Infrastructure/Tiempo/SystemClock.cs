using Flt.Application.Comun;

namespace Flt.Infrastructure.Tiempo;

public sealed class SystemClock(TimeProvider timeProvider) : IClock
{
    // República Dominicana está en UTC-4 todo el año.
    public static readonly TimeSpan DesfaseSantoDomingo = TimeSpan.FromHours(-4);

    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();

    public DateTimeOffset AhoraSantoDomingo => UtcNow.ToOffset(DesfaseSantoDomingo);
}
