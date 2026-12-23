using Flt.Application.Common;

namespace Flt.Infrastructure.Clock;

public sealed class SystemClock(TimeProvider timeProvider) : IClock
{
    // República Dominicana está en UTC-4 todo el año.
    public static readonly TimeSpan SantoDomingoOffset = TimeSpan.FromHours(-4);

    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();

    public DateTimeOffset SantoDomingoNow => UtcNow.ToOffset(SantoDomingoOffset);
}
