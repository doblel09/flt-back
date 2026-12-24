using System.Net;
using System.Text;
using Flt.Application.Visits;
using Flt.Infrastructure.Visits;
using Microsoft.Extensions.Options;

using Microsoft.Extensions.Configuration;

namespace Flt.UnitTests.Visits;

public class TravelProvidersTests
{
    private static readonly GeoPoint From = new(18.5, -69.85);
    private static readonly GeoPoint To = new(18.4861, -69.8312);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }

    private static GoogleRoutesTravelTimeProvider Google(StubHandler handler, string? key = "clave-de-prueba")
        => new(new HttpClient(handler), Options.Create(new TravelOptions { Google = { ApiKey = key } }));

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task The_straight_line_between_two_points_is_the_haversine_distance()
    {
        var route = await new StraightLineTravelTimeProvider().GetRouteAsync(new GeoPoint(0, 0), new GeoPoint(0, 1), default);

        Assert.InRange(route.DistanceMeters, 111_000m, 111_400m); // un grado de longitud en el ecuador
        Assert.True(route.DurationSeconds > 0);
    }

    [Fact]
    public async Task The_same_point_is_zero_meters()
        => Assert.Equal(0m, (await new StraightLineTravelTimeProvider().GetRouteAsync(From, From, default)).DistanceMeters);

    [Fact]
    public async Task Google_returns_the_meters_and_seconds_of_the_first_route_and_sends_the_key_in_a_header_not_the_url()
    {
        var handler = new StubHandler(_ => Json("""{"routes":[{"distanceMeters":8440,"duration":"912s"}]}"""));

        var route = await Google(handler).GetRouteAsync(From, To, default);

        Assert.Equal(8440m, route.DistanceMeters);
        Assert.Equal(912, route.DurationSeconds);
        Assert.Equal("clave-de-prueba", handler.Last!.Headers.GetValues("X-Goog-Api-Key").Single());
        Assert.DoesNotContain("clave-de-prueba", handler.Last.RequestUri!.ToString());
        Assert.Contains("\"DRIVE\"", handler.LastBody);
        Assert.Contains("18.5", handler.LastBody);
    }

    [Fact]
    public async Task Google_with_no_distance_field_means_the_same_place()
    {
        var route = await Google(new StubHandler(_ => Json("""{"routes":[{"duration":"0s"}]}"""))).GetRouteAsync(From, To, default);

        Assert.Equal(0m, route.DistanceMeters);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{}")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"status":"RESOURCE_EXHAUSTED"}}""")]
    [InlineData(HttpStatusCode.OK, """{"routes":[]}""")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.OK, "esto no es json")]
    public async Task Google_failures_become_a_travel_provider_exception(HttpStatusCode status, string body)
        => await Assert.ThrowsAsync<TravelProviderException>(() => Google(new StubHandler(_ => Json(body, status))).GetRouteAsync(From, To, default));

    [Fact]
    public async Task Google_without_a_key_fails_without_calling_out()
    {
        var handler = new StubHandler(_ => Json("{}"));

        await Assert.ThrowsAsync<TravelProviderException>(() => Google(handler, key: null).GetRouteAsync(From, To, default));

        Assert.Null(handler.Last);
    }

    [Fact]
    public async Task A_network_error_becomes_a_travel_provider_exception()
        => await Assert.ThrowsAsync<TravelProviderException>(() => Google(new StubHandler(_ => throw new HttpRequestException("sin red"))).GetRouteAsync(From, To, default));

    [Fact]
    public async Task When_the_caller_cancels_the_cancellation_goes_through()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Google(new StubHandler(_ => throw new OperationCanceledException(cts.Token))).GetRouteAsync(From, To, cts.Token));
    }

    [Theory]
    [InlineData("Google", true)]
    [InlineData("straightline", true)]
    [InlineData("Otro", false)]
    public void The_provider_must_be_known(string provider, bool valid)
        => Assert.Equal(valid, new TravelOptionsValidator().Validate(null, new TravelOptions { Provider = provider }).Succeeded);

    [Theory]
    [InlineData(0, false)]
    [InlineData(10, true)]
    [InlineData(61, false)]
    public void The_timeout_must_be_reasonable(int seconds, bool valid)
        => Assert.Equal(valid, new TravelOptionsValidator().Validate(null, new TravelOptions { Google = { TimeoutSeconds = seconds } }).Succeeded);

    [Theory]
    [InlineData(0, 4, 24, null, false)]
    [InlineData(2, 0, 24, null, false)]
    [InlineData(2, 4, 0, null, false)]
    [InlineData(2, 4, 24, 0, false)]
    [InlineData(2, 4, 24, null, true)]
    [InlineData(2, 4, 24, 500, true)]
    public void The_limits_must_be_positive_and_the_daily_limit_is_optional(int perSession, int perIp, int windowHours, int? daily, bool valid)
        => Assert.Equal(valid, new TravelOptionsValidator().Validate(null, new TravelOptions
        {
            DailyLimit = daily, Limits = { PerSession = perSession, PerIp = perIp, WindowHours = windowHours },
        }).Succeeded);

    [Fact]
    public void By_default_a_session_gets_2_points_an_ip_gets_4_in_24_hours_and_there_is_no_daily_limit()
    {
        var options = new TravelOptions();

        Assert.Equal((2, 4, 24), (options.Limits.PerSession, options.Limits.PerIp, options.Limits.WindowHours));
        Assert.Null(options.DailyLimit);
    }

    [Fact]
    public async Task Google_asks_once_and_does_not_retry_when_its_quota_is_exhausted()
    {
        var calls = 0;
        var handler = new StubHandler(_ => { calls++; return Json("""{"error":{"status":"RESOURCE_EXHAUSTED"}}""", HttpStatusCode.TooManyRequests); });

        var error = await Assert.ThrowsAsync<TravelProviderException>(() => Google(handler).GetRouteAsync(From, To, default));

        Assert.Equal(1, calls);
        Assert.Contains("429", error.Message);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("500", 500)]
    public void An_empty_daily_limit_in_the_environment_means_no_limit(string value, int? expected)
    {
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Travel:DailyLimit"] = value }).Build();

        var options = configuration.GetSection(TravelOptions.SectionName).Get<TravelOptions>()!;

        Assert.Equal(expected, options.DailyLimit);
    }
}
