using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Visits;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flt.IntegrationTests.Visits;

/// <summary>TAR-03, TAR-04, TAR-06 (la parte del cobro), TAR-07 y REP-03: el cobro de la visita.</summary>
public class VisitQuoteTests
{
    private const string Url = "/v1/visits/quote";
    private static readonly object Door = new { latitude = 18.4861, longitude = -69.8312 };

    private static (ApiFactory Factory, FakeTravelTimeProvider Travel) Create(Action<Dictionary<string, string?>>? configure = null)
    {
        var travel = new FakeTravelTimeProvider();
        var factory = new ApiFactory(configure: configure, configureServices: s =>
        {
            s.RemoveAll<ITravelTimeProvider>();
            s.AddSingleton<ITravelTimeProvider>(travel);
        });
        return (factory, travel);
    }

    private static async Task SetRates(HttpClient client, decimal baseFee = 1000, decimal perKm = 50, int coverage = 15, bool startPoint = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/v1/panel/rates") { Content = JsonContent.Create(new
        {
            baseFee, perKmFee = perKm, coverageKm = coverage, bufferMinutes = 15,
            startLatitude = startPoint ? (double?)18.5 : null, startLongitude = startPoint ? (double?)-69.85 : null,
        }) };
        request.Headers.Add(TestAuthHandler.RoleHeader, "Administrator");
        request.Headers.Add(TestAuthHandler.UserHeader, "aaaaaaaa-0000-0000-0000-000000000001");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }

    private static async Task SetWhatsApp(HttpClient client, string number)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/v1/panel/business") { Content = JsonContent.Create(new { name = "FLT Technologies", whatsApp = number }) };
        request.Headers.Add(TestAuthHandler.RoleHeader, "Administrator");
        request.Headers.Add(TestAuthHandler.UserHeader, "aaaaaaaa-0000-0000-0000-000000000001");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }

    private static Task<HttpResponseMessage> Quote(HttpClient client, object? body = null) => client.PostAsJsonAsync(Url, body ?? Door);

    private static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    // --- TAR-03 y REP-03 ------------------------------------------------------------------------------

    [Fact]
    public async Task TAR_03_REP_03_8_44_km_at_50_per_km_gives_8_4_km_420_for_distance_and_1420_in_total()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        travel.Meters = 8440;

        var response = await Quote(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var quote = await Json(response);
        Assert.Equal("Covered", quote.GetProperty("status").GetString());
        Assert.Equal(8.4m, quote.GetProperty("distanceKm").GetDecimal());
        Assert.Equal(1000m, quote.GetProperty("baseFee").GetDecimal());
        Assert.Equal(420m, quote.GetProperty("distanceFee").GetDecimal());
        Assert.Equal(1420m, quote.GetProperty("total").GetDecimal());
        Assert.Equal(15, quote.GetProperty("coverageKm").GetInt32());
    }

    [Theory]
    [InlineData("Equipment")]
    [InlineData("equipment")]
    public async Task EQU_06_a_quote_for_equipment_keeps_the_distance_and_the_coverage_but_returns_no_amounts(string purpose)
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        travel.Meters = 8440;

        var quote = await Json(await Quote(client, new { latitude = 18.4861, longitude = -69.8312, purpose }));

        Assert.Equal("Covered", quote.GetProperty("status").GetString());
        Assert.Equal(8.4m, quote.GetProperty("distanceKm").GetDecimal());
        Assert.Equal((0m, 0m, 0m), (quote.GetProperty("baseFee").GetDecimal(), quote.GetProperty("distanceFee").GetDecimal(), quote.GetProperty("total").GetDecimal()));
        Assert.Equal(15, quote.GetProperty("coverageKm").GetInt32());
    }

    [Fact]
    public async Task EQU_06_a_quote_for_equipment_beyond_the_coverage_still_offers_whatsapp()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        await SetWhatsApp(client, "+18095550100");
        travel.Meters = 15100;

        var quote = await Json(await Quote(client, new { latitude = 18.4861, longitude = -69.8312, purpose = "Equipment" }));

        Assert.Equal(("OutOfZone", 15.1m, "+18095550100"), (quote.GetProperty("status").GetString(), quote.GetProperty("distanceKm").GetDecimal(), quote.GetProperty("whatsApp").GetString()));
    }

    [Fact]
    public async Task EQU_06_a_quote_without_purpose_or_for_repair_charges_as_before()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        travel.Meters = 8440;

        foreach (var body in new object[] { Door, new { latitude = 18.4861, longitude = -69.8312, purpose = "Repair" } })
        {
            var quote = await Json(await Quote(client, body));
            Assert.Equal((1000m, 420m, 1420m), (quote.GetProperty("baseFee").GetDecimal(), quote.GetProperty("distanceFee").GetDecimal(), quote.GetProperty("total").GetDecimal()));
        }
    }

    [Fact]
    public async Task TAR_03_the_route_goes_from_the_start_point_to_the_door()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);

        await Quote(client, new { latitude = 18.4861, longitude = -69.8312 });

        Assert.Equal(new GeoPoint(18.5, -69.85), travel.LastFrom);
        Assert.Equal(new GeoPoint(18.4861, -69.8312), travel.LastTo);
    }

    [Fact]
    public async Task TAR_03_the_total_is_rounded_to_the_peso()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client, baseFee: 1000.50m, perKm: 50);
        travel.Meters = 8440;

        var quote = await Json(await Quote(client));

        Assert.Equal(1421m, quote.GetProperty("total").GetDecimal()); // 1000.50 + 420
    }

    [Fact]
    public async Task The_quote_uses_the_rates_the_business_has_now()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        travel.Meters = 10000;
        await SetRates(client, baseFee: 1000, perKm: 50);
        Assert.Equal(1500m, (await Json(await Quote(client))).GetProperty("total").GetDecimal());

        await SetRates(client, baseFee: 1200, perKm: 60);

        Assert.Equal(1800m, (await Json(await Quote(client))).GetProperty("total").GetDecimal());
    }

    // --- TAR-04 -----------------------------------------------------------------------------------------

    [Fact]
    public async Task TAR_04_15_0_km_is_covered()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        travel.Meters = 15000;

        var quote = await Json(await Quote(client));

        Assert.Equal("Covered", quote.GetProperty("status").GetString());
        Assert.Equal(1750m, quote.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task TAR_04_15_1_km_is_out_of_the_zone_with_no_charge_and_the_whatsapp_number()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        await SetWhatsApp(client, "+1 809 555 0100");
        travel.Meters = 15100;

        var quote = await Json(await Quote(client));

        Assert.Equal("OutOfZone", quote.GetProperty("status").GetString());
        Assert.Equal(15.1m, quote.GetProperty("distanceKm").GetDecimal());
        Assert.Equal(0m, quote.GetProperty("total").GetDecimal());
        Assert.Equal(0m, quote.GetProperty("baseFee").GetDecimal());
        Assert.Equal("+1 809 555 0100", quote.GetProperty("whatsApp").GetString());
    }

    [Fact]
    public async Task TAR_04_out_of_the_zone_without_a_whatsapp_number_does_not_invent_one()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        travel.Meters = 30000;

        var quote = await Json(await Quote(client));

        Assert.Equal("OutOfZone", quote.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("whatsApp").ValueKind);
    }

    [Fact]
    public async Task TAR_04_inside_the_zone_the_whatsapp_number_is_not_sent()
    {
        var (factory, _) = Create();
        using var f = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        await SetWhatsApp(client, "+1 809 555 0100");

        Assert.Equal(JsonValueKind.Null, (await Json(await Quote(client))).GetProperty("whatsApp").ValueKind);
    }

    [Fact]
    public async Task TAR_04_the_coverage_is_the_one_in_settings()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client, coverage: 25);
        travel.Meters = 24000;
        Assert.Equal("Covered", (await Json(await Quote(client))).GetProperty("status").GetString());

        travel.Meters = 25100;
        var other = new { latitude = 18.40, longitude = -69.90 }; // otro punto: el de antes ya está en la caché (TAR-08)
        Assert.Equal("OutOfZone", (await Json(await Quote(client, other))).GetProperty("status").GetString());
    }

    // --- TAR-06 -----------------------------------------------------------------------------------------

    [Fact]
    public async Task TAR_06_when_the_route_service_fails_the_answer_is_unavailable_with_no_charge()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);
        travel.Fails = true;

        var response = await Quote(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var quote = await Json(response);
        Assert.Equal("Unavailable", quote.GetProperty("status").GetString());
        Assert.Equal(0m, quote.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task TAR_06_without_a_start_point_no_visit_is_offered_and_the_route_service_is_not_asked()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client, startPoint: false);

        var quote = await Json(await Quote(client));

        Assert.Equal("Unavailable", quote.GetProperty("status").GetString());
        Assert.Equal(0, travel.Calls);
    }

    // --- TAR-07 -----------------------------------------------------------------------------------------

    [Fact]
    public async Task TAR_07_no_answer_carries_the_start_point_of_the_technician()
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);

        foreach (var meters in new[] { 8440m, 30000m })
        {
            travel.Meters = meters;
            var text = await (await Quote(client)).Content.ReadAsStringAsync();
            Assert.DoesNotContain("18.5", text);
            Assert.DoesNotContain("69.85", text);
            Assert.DoesNotContain("startLatitude", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // --- entradas y límites -----------------------------------------------------------------------------

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 181)]
    [InlineData(0, -181)]
    public async Task A_point_outside_the_world_is_a_bad_request_and_the_route_service_is_not_asked(double latitude, double longitude)
    {
        var (factory, travel) = Create();
        using var _ = factory;
        var client = factory.CreateClient();
        await SetRates(client);

        var response = await Quote(client, new { latitude, longitude });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("UBICACION_INVALIDA", (await Json(response)).GetProperty("code").GetString());
        Assert.Equal(0, travel.Calls);
    }

    [Fact]
    public async Task A_point_with_a_missing_coordinate_is_a_bad_request()
    {
        var (factory, _) = Create();
        using var f = factory;
        var client = factory.CreateClient();

        var response = await Quote(client, new { latitude = 18.4 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", (await Json(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_quote_is_public_and_does_not_need_a_session()
    {
        var (factory, _) = Create();
        using var f = factory;
        var client = factory.CreateClient();
        await SetRates(client);

        Assert.Equal(HttpStatusCode.OK, (await Quote(client)).StatusCode); // sin cabeceras de rol
    }

    [Fact]
    public async Task Too_many_quotes_from_one_visitor_get_a_429_with_the_wait_by_the_general_public_limit()
    {
        var (factory, _) = Create(c => c["RateLimits:Public:PermitLimit"] = "3");
        using var f = factory;
        var client = factory.CreateClient();
        await SetRates(client);

        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Quote(client)).StatusCode);
        var blocked = await Quote(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.Contains("Retry-After"));
    }
}
