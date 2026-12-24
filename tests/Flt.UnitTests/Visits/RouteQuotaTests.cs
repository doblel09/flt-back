using Flt.Application.Common;
using Flt.Infrastructure.Visits;
using Microsoft.Extensions.Options;

namespace Flt.UnitTests.Visits;

/// <summary>TAR-09: la regla del cupo (2 puntos por sesión, 4 por IP, 24 horas) y el tope diario opcional.</summary>
public class RouteQuotaTests
{
    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
        public DateTimeOffset SantoDomingoNow => UtcNow.ToOffset(TimeSpan.FromHours(-4));
    }

    private static (InMemoryRouteQuota Quota, FakeClock Clock) Create(int session = 2, int ip = 4, int hours = 24, int? daily = null)
    {
        var clock = new FakeClock();
        var options = Options.Create(new TravelOptions { DailyLimit = daily, Limits = { PerSession = session, PerIp = ip, WindowHours = hours } });
        return (new InMemoryRouteQuota(options, clock), clock);
    }

    [Fact]
    public void A_session_gets_two_different_points_and_the_third_is_denied_with_the_session_limit()
    {
        var (quota, _) = Create();

        Assert.True(quota.TryReservePoint("s1", "1.1.1.1", "a").Granted);
        Assert.True(quota.TryReservePoint("s1", "1.1.1.1", "b").Granted);
        var third = quota.TryReservePoint("s1", "1.1.1.1", "c");

        Assert.False(third.Granted);
        Assert.Equal(2, third.Limit);
    }

    [Fact]
    public void A_repeated_point_does_not_count()
    {
        var (quota, _) = Create();

        for (var i = 0; i < 10; i++) Assert.True(quota.TryReservePoint("s1", "1.1.1.1", "a").Granted);

        Assert.True(quota.TryReservePoint("s1", "1.1.1.1", "b").Granted);
    }

    [Fact]
    public void An_ip_gets_four_points_across_sessions_and_the_fifth_is_denied_with_the_ip_limit()
    {
        var (quota, _) = Create();

        foreach (var (session, point) in new[] { ("s1", "a"), ("s2", "b"), ("s3", "c"), ("s4", "d") })
            Assert.True(quota.TryReservePoint(session, "1.1.1.1", point).Granted);
        var fifth = quota.TryReservePoint("s5", "1.1.1.1", "e");

        Assert.False(fifth.Granted);
        Assert.Equal(4, fifth.Limit);
        Assert.True(quota.TryReservePoint("s5", "2.2.2.2", "e").Granted);
    }

    [Fact]
    public void A_session_that_changes_ip_is_still_limited_by_the_session()
    {
        var (quota, _) = Create();
        quota.TryReservePoint("s1", "1.1.1.1", "a");
        quota.TryReservePoint("s1", "2.2.2.2", "b");

        var third = quota.TryReservePoint("s1", "3.3.3.3", "c");

        Assert.False(third.Granted);
        Assert.Equal(2, third.Limit);
    }

    [Fact]
    public void A_denied_request_does_not_spend_anything()
    {
        var (quota, _) = Create();
        quota.TryReservePoint("s1", "1.1.1.1", "a");
        quota.TryReservePoint("s1", "1.1.1.1", "b");
        quota.TryReservePoint("s1", "1.1.1.1", "c"); // negado: la IP no debe quedar con 3

        Assert.True(quota.TryReservePoint("s2", "1.1.1.1", "d").Granted);
        Assert.True(quota.TryReservePoint("s3", "1.1.1.1", "e").Granted);
        Assert.False(quota.TryReservePoint("s4", "1.1.1.1", "f").Granted); // a, b, d, e
    }

    [Fact]
    public void Releasing_a_reservation_gives_the_room_back()
    {
        var (quota, _) = Create();
        quota.TryReservePoint("s1", "1.1.1.1", "a");
        var second = quota.TryReservePoint("s1", "1.1.1.1", "b");

        quota.Release(second);

        Assert.True(quota.TryReservePoint("s1", "1.1.1.1", "c").Granted);
        Assert.False(quota.TryReservePoint("s1", "1.1.1.1", "d").Granted);
    }

    [Fact]
    public void Releasing_a_repeated_point_does_not_remove_the_one_that_already_counted()
    {
        var (quota, _) = Create();
        var first = quota.TryReservePoint("s1", "1.1.1.1", "a");
        var again = quota.TryReservePoint("s1", "1.1.1.1", "a");

        quota.Release(again);

        quota.TryReservePoint("s1", "1.1.1.1", "b");
        Assert.False(quota.TryReservePoint("s1", "1.1.1.1", "c").Granted); // «a» sigue contando
        Assert.True(first.Granted);
    }

    [Fact]
    public void After_the_window_the_room_comes_back()
    {
        var (quota, clock) = Create();
        quota.TryReservePoint("s1", "1.1.1.1", "a");
        quota.TryReservePoint("s1", "1.1.1.1", "b");

        clock.UtcNow += TimeSpan.FromHours(23.9);
        Assert.False(quota.TryReservePoint("s1", "1.1.1.1", "c").Granted);

        clock.UtcNow += TimeSpan.FromMinutes(7);
        Assert.True(quota.TryReservePoint("s1", "1.1.1.1", "c").Granted);
    }

    [Fact]
    public void Many_threads_at_the_same_time_never_exceed_the_limit()
    {
        var (quota, _) = Create(session: 2, ip: 100);

        var granted = 0;
        Parallel.For(0, 200, i =>
        {
            if (quota.TryReservePoint("s1", "1.1.1.1", $"p{i}").Granted) Interlocked.Increment(ref granted);
        });

        Assert.Equal(2, granted);
    }

    [Fact]
    public void Many_threads_from_many_sessions_never_exceed_the_ip_limit()
    {
        var (quota, _) = Create(session: 2, ip: 4);

        var granted = 0;
        Parallel.For(0, 200, i =>
        {
            if (quota.TryReservePoint($"s{i}", "1.1.1.1", $"p{i}").Granted) Interlocked.Increment(ref granted);
        });

        Assert.Equal(4, granted);
    }

    [Fact]
    public void Without_a_daily_limit_every_call_is_allowed()
    {
        var (quota, _) = Create();

        for (var i = 0; i < 1000; i++) Assert.True(quota.TryReserveCall());
    }

    [Fact]
    public void The_daily_limit_stops_the_calls_and_comes_back_the_next_day_in_santo_domingo()
    {
        var (quota, clock) = Create(daily: 3);
        Assert.True(quota.TryReserveCall());
        Assert.True(quota.TryReserveCall());
        Assert.True(quota.TryReserveCall());
        Assert.False(quota.TryReserveCall());

        clock.UtcNow += TimeSpan.FromHours(10); // 01:00 UTC del 11 = 21:00 del 10 en Santo Domingo: sigue el mismo día
        Assert.False(quota.TryReserveCall());

        clock.UtcNow += TimeSpan.FromHours(4); // ya es el 11 en Santo Domingo
        Assert.True(quota.TryReserveCall());
    }

    [Fact]
    public void A_released_call_does_not_count_toward_the_daily_limit()
    {
        var (quota, _) = Create(daily: 1);
        Assert.True(quota.TryReserveCall());

        quota.ReleaseCall();

        Assert.True(quota.TryReserveCall());
        Assert.False(quota.TryReserveCall());
    }
}
