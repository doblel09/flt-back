using Flt.Infrastructure.Clock;

namespace Flt.UnitTests.Clock;

public class SystemClockTests
{
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void UtcNow_returns_the_time_in_utc()
    {
        var clock = new SystemClock(new FixedTimeProvider(new DateTimeOffset(2026, 3, 10, 15, 0, 0, TimeSpan.Zero)));

        Assert.Equal(TimeSpan.Zero, clock.UtcNow.Offset);
        Assert.Equal(15, clock.UtcNow.Hour);
    }

    [Fact]
    public void SantoDomingoNow_subtracts_four_hours_from_utc()
    {
        var clock = new SystemClock(new FixedTimeProvider(new DateTimeOffset(2026, 3, 10, 15, 0, 0, TimeSpan.Zero)));

        Assert.Equal(TimeSpan.FromHours(-4), clock.SantoDomingoNow.Offset);
        Assert.Equal(11, clock.SantoDomingoNow.Hour);
        Assert.Equal(clock.UtcNow, clock.SantoDomingoNow);
    }

    [Fact]
    public void SantoDomingoNow_crosses_midnight_into_the_previous_day()
    {
        var clock = new SystemClock(new FixedTimeProvider(new DateTimeOffset(2026, 7, 1, 2, 30, 0, TimeSpan.Zero)));

        Assert.Equal(new DateOnly(2026, 6, 30), DateOnly.FromDateTime(clock.SantoDomingoNow.DateTime));
        Assert.Equal(22, clock.SantoDomingoNow.Hour);
    }

    [Fact]
    public void There_is_no_daylight_saving_time_in_january_or_july()
    {
        foreach (var month in new[] { 1, 7 })
        {
            var clock = new SystemClock(new FixedTimeProvider(new DateTimeOffset(2026, month, 15, 12, 0, 0, TimeSpan.Zero)));
            Assert.Equal(TimeSpan.FromHours(-4), clock.SantoDomingoNow.Offset);
        }
    }
}
