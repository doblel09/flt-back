using Flt.Application.Common;
using Flt.Application.Health;

namespace Flt.UnitTests.Health;

public class HealthServiceTests
{
    private sealed class FakeProbe(bool available) : IDatabaseProbe
    {
        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(available);
    }

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
        public DateTimeOffset SantoDomingoNow => UtcNow.ToOffset(TimeSpan.FromHours(-4));
    }

    [Fact]
    public async Task With_the_database_available_it_is_healthy_and_carries_the_santo_domingo_time()
    {
        var service = new HealthService(new FakeProbe(true), new FakeClock());

        var result = await service.GetAsync(CancellationToken.None);

        Assert.True(result.IsHealthy);
        Assert.Equal("ok", result.Health!.Status);
        Assert.Equal(TimeSpan.FromHours(-4), result.Health.SantoDomingoTime.Offset);
    }

    [Fact]
    public async Task With_the_database_down_it_is_not_healthy()
    {
        var service = new HealthService(new FakeProbe(false), new FakeClock());

        var result = await service.GetAsync(CancellationToken.None);

        Assert.False(result.IsHealthy);
        Assert.Null(result.Health);
    }
}
