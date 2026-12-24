using Flt.Application.Common;
using Flt.Application.Visits;
using Flt.Infrastructure.Visits;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Flt.UnitTests.Visits;

/// <summary>TAR-08 y TAR-09: la caché por par de puntos y el único camino hacia el servicio de rutas.</summary>
public class RouteCacheAndResolverTests
{
    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
        public DateTimeOffset SantoDomingoNow => UtcNow.ToOffset(TimeSpan.FromHours(-4));
    }

    private sealed class FakeTravel : ITravelTimeProvider
    {
        public int Calls { get; private set; }
        public bool Fails { get; set; }

        public Task<TravelRoute> GetRouteAsync(GeoPoint from, GeoPoint to, CancellationToken cancellationToken)
        {
            Calls++;
            return Fails ? throw new TravelProviderException("falla") : Task.FromResult(new TravelRoute(8440, 900));
        }
    }

    private sealed class FakeVisitor(string session = "s1", string ip = "1.1.1.1") : IVisitorContext
    {
        public string SessionId { get; } = session;
        public string Ip { get; } = ip;
        public bool IsStaff => false;
    }

    private static readonly GeoPoint Start = new(18.5, -69.85);

    private static (VisitRouteResolver Resolver, FakeTravel Travel, FakeClock Clock) Create(int? daily = null)
    {
        var clock = new FakeClock();
        var options = Options.Create(new TravelOptions { DailyLimit = daily });
        var travel = new FakeTravel();
        return (new VisitRouteResolver(travel, new InMemoryRouteCache(options, clock), new InMemoryRouteQuota(options, clock), new FakeVisitor(), NullLogger<VisitRouteResolver>.Instance), travel, clock);
    }

    [Fact]
    public void The_point_key_rounds_to_four_decimals_with_a_dot_whatever_the_culture()
    {
        Assert.Equal("18.4861,-69.8312", VisitRouteResolver.PointKey(new GeoPoint(18.48612, -69.83118)));
        Assert.Equal(VisitRouteResolver.PointKey(new GeoPoint(18.48610, -69.83120)), VisitRouteResolver.PointKey(new GeoPoint(18.486149, -69.831151)));
        Assert.NotEqual(VisitRouteResolver.PointKey(new GeoPoint(18.4861, -69.8312)), VisitRouteResolver.PointKey(new GeoPoint(18.4862, -69.8312)));
    }

    [Fact]
    public async Task The_second_ask_for_the_same_door_reads_the_cache()
    {
        var (resolver, travel, _) = Create();

        await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4861, -69.8312), default);
        var again = await resolver.ResolveDoorAsync(Start, new GeoPoint(18.48612, -69.83118), default);

        Assert.NotNull(again.Route);
        Assert.Equal(1, travel.Calls);
    }

    [Fact]
    public async Task A_trip_between_two_points_is_cached_and_costs_no_visitor_room()
    {
        var (resolver, travel, _) = Create();

        for (var i = 0; i < 5; i++) Assert.NotNull(await resolver.GetTripAsync(new GeoPoint(18.4 + i * 0.01, -69.9), new GeoPoint(18.4861, -69.8312), default));
        for (var i = 0; i < 5; i++) Assert.NotNull(await resolver.GetTripAsync(new GeoPoint(18.4 + i * 0.01, -69.9), new GeoPoint(18.4861, -69.8312), default));

        Assert.Equal(5, travel.Calls);
        Assert.NotNull((await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4861, -69.8312), default)).Route); // el cupo sigue entero
    }

    [Fact]
    public async Task A_failure_is_not_cached_and_returns_no_route()
    {
        var (resolver, travel, _) = Create();
        travel.Fails = true;
        var failed = await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4861, -69.8312), default);
        Assert.Null(failed.Route);
        Assert.False(failed.LimitReached);
        Assert.Null(await resolver.GetTripAsync(new GeoPoint(18.4, -69.9), new GeoPoint(18.4861, -69.8312), default));

        travel.Fails = false;

        Assert.NotNull((await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4861, -69.8312), default)).Route);
    }

    [Fact]
    public async Task Failures_do_not_spend_the_room_of_the_visitor()
    {
        var (resolver, travel, _) = Create();
        travel.Fails = true;
        for (var i = 0; i < 5; i++) await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4 + i * 0.01, -69.9), default);
        travel.Fails = false;

        Assert.NotNull((await resolver.ResolveDoorAsync(Start, new GeoPoint(18.30, -69.9), default)).Route);
        Assert.NotNull((await resolver.ResolveDoorAsync(Start, new GeoPoint(18.31, -69.9), default)).Route);
        var third = await resolver.ResolveDoorAsync(Start, new GeoPoint(18.32, -69.9), default);
        Assert.True(third.LimitReached);
        Assert.Equal(2, third.Limit);
    }

    [Fact]
    public async Task A_denied_ask_does_not_reach_the_route_service()
    {
        var (resolver, travel, _) = Create();
        await resolver.ResolveDoorAsync(Start, new GeoPoint(18.40, -69.9), default);
        await resolver.ResolveDoorAsync(Start, new GeoPoint(18.41, -69.9), default);

        var denied = await resolver.ResolveDoorAsync(Start, new GeoPoint(18.42, -69.9), default);

        Assert.True(denied.LimitReached);
        Assert.Null(denied.Route);
        Assert.Equal(2, travel.Calls);
    }

    [Fact]
    public async Task The_cache_expires_after_24_hours()
    {
        var (resolver, travel, clock) = Create();
        await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4861, -69.8312), default);

        clock.UtcNow += TimeSpan.FromHours(23);
        await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4861, -69.8312), default);
        Assert.Equal(1, travel.Calls);

        clock.UtcNow += TimeSpan.FromHours(2);
        await resolver.ResolveDoorAsync(Start, new GeoPoint(18.4861, -69.8312), default);
        Assert.Equal(2, travel.Calls);
    }

    [Fact]
    public async Task The_daily_limit_answers_with_no_route_and_no_limit_reached_and_spends_no_room()
    {
        var (resolver, travel, _) = Create(daily: 1);
        await resolver.ResolveDoorAsync(Start, new GeoPoint(18.40, -69.9), default);

        var blocked = await resolver.ResolveDoorAsync(Start, new GeoPoint(18.41, -69.9), default);
        Assert.Null(blocked.Route);
        Assert.False(blocked.LimitReached);
        Assert.Null(await resolver.GetTripAsync(new GeoPoint(18.3, -69.9), new GeoPoint(18.40, -69.9), default));
        Assert.Equal(1, travel.Calls);
    }

    [Fact]
    public async Task The_cache_stores_only_coordinates_keys()
    {
        var options = Options.Create(new TravelOptions());
        var cache = new InMemoryRouteCache(options, new FakeClock());
        cache.Set("18.5000,-69.8500>18.4861,-69.8312", new TravelRoute(8440, 900));

        Assert.True(cache.TryGet("18.5000,-69.8500>18.4861,-69.8312", out var route));
        Assert.Equal(900, route.DurationSeconds);
        using (await cache.LockAsync("x", default)) { }
        Assert.False(cache.TryGet("otra", out _));
    }
}
