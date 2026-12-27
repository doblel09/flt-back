using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.IntegrationTests.Orders;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Visits;

/// <summary>
/// TAR-08 (el cálculo se hace una vez, al continuar, y lo demás lo lee de la caché) y TAR-09 (cada sesión calcula hasta 2 puntos distintos
/// y cada IP hasta 4 en 24 horas). Todo con el servicio de rutas falso: aquí nunca se llama a Google.
/// </summary>
public class RouteLimitsTests : StoreTestBase
{
    private const string Url = "/v1/visits/quote";

    private static readonly object A = new { latitude = 18.4861, longitude = -69.8312 };
    private static readonly object B = new { latitude = 18.4700, longitude = -69.8500 };
    private static readonly object C = new { latitude = 18.4600, longitude = -69.8700 };
    private static readonly object D = new { latitude = 18.4500, longitude = -69.8900 };
    private static readonly object E = new { latitude = 18.4400, longitude = -69.9100 };

    /// <summary>Con las cookies de sesión sin «Secure» para que el cliente de pruebas (http) las guarde y las devuelva.</summary>
    private static Task<OrdersApi> Create(Action<Dictionary<string, string?>>? configure = null) => CreateOrders(s =>
    {
        s["Auth:SecureCookies"] = "false";
        s["Travel:Limits:PerSession"] = "2";
        s["Travel:Limits:PerIp"] = "4";
        s["RateLimits:Public:PermitLimit"] = "1000";
        s["RateLimits:Orders:PermitLimit"] = "1000";
        configure?.Invoke(s);
    });

    private static async Task<JsonElement> Quote(HttpClient client, object point, string? ip = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent.Create(point) };
        if (ip is not null) request.Headers.Add(TestRemoteAddressFilter.Header, ip);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static string Status(JsonElement quote) => quote.GetProperty("status").GetString()!;

    private static string? Reason(JsonElement quote) => quote.GetProperty("reason").GetString();

    private static async Task<HttpResponseMessage> QuoteRaw(HttpClient client, object point)
        => await client.PostAsJsonAsync(Url, point);

    // ---- TAR-08 ----

    [Fact]
    public async Task TAR_08_nothing_is_asked_to_the_route_service_until_the_visitor_continues()
    {
        using var api = await Create();

        // Se ven los ajustes, la lista de marcas y las horas publicadas: ninguna es un cálculo.
        await api.Client.GetAsync("/v1/brands");

        Assert.Equal(0, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_08_continuing_then_the_calendar_the_hold_and_the_repair_make_one_calculation_in_total()
    {
        using var api = await Create();

        Assert.Equal("Covered", Status(await Quote(api.Client, A)));
        Assert.Equal(1, api.Travel.Calls);

        var slots = await Json(await PostSlots(api.Client, A));
        Assert.Contains("08:00", DaySlots(slots, Tomorrow));
        var hold = await HoldId(api.Client);
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), hold));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, api.Travel.Calls);
        Assert.Equal(1, await Query(api, db => db.Appointments.CountAsync()));
    }

    [Fact]
    public async Task TAR_08_the_equipment_order_reads_the_calculation_too()
    {
        using var api = await Create();
        var product = await NewProduct(api);
        var items = new[] { Item(product) };
        await Quote(api.Client, A);

        await PostSlots(api.Client, new { latitude = 18.4861, longitude = -69.8312, items });
        var placed = await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items), items));

        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        Assert.Equal(1, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_08_the_calendar_trips_between_visits_are_measured_once_per_pair_of_points()
    {
        using var api = await Create();
        await AddAppointment(new Api(api.Factory, api.Travel), Tomorrow, "09:00", "10:00");
        await Quote(api.Client, A); // 1: puerta

        await PostSlots(api.Client, A); // 2: el viaje de la visita vecina a la puerta
        await PostSlots(api.Client, A);
        await HoldId(api.Client, "13:00");

        Assert.Equal(2, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_08_the_calendar_of_a_point_that_was_not_calculated_and_has_no_room_is_unavailable()
    {
        using var api = await Create(s => s["Travel:Limits:PerSession"] = "1");
        await Quote(api.Client, A);

        var slots = await Json(await PostSlots(api.Client, B));

        Assert.Equal("Unavailable", Status(slots));
        Assert.Equal(1, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_08_a_point_that_differs_only_after_the_fourth_decimal_uses_the_same_calculation()
    {
        using var api = await Create();
        await Quote(api.Client, new { latitude = 18.48610, longitude = -69.83120 });

        await Quote(api.Client, new { latitude = 18.486149, longitude = -69.831151 });

        Assert.Equal(1, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_08_the_cache_keeps_the_route_not_the_rates_a_rate_change_is_charged_to_the_next_quote()
    {
        using var api = await Create();
        api.Travel.Meters = 10000;
        Assert.Equal(1500m, (await Quote(api.Client, A)).GetProperty("total").GetDecimal());

        var rates = new { baseFee = 2000, perKmFee = 100, coverageKm = 15, bufferMinutes = 15, startLatitude = 18.5, startLongitude = -69.85 };
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/rates", "Administrator", rates))).StatusCode);

        Assert.Equal(3000m, (await Quote(api.Client, A)).GetProperty("total").GetDecimal());
        Assert.Equal(1, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_08_if_the_start_point_changes_the_cached_route_is_not_reused()
    {
        using var api = await Create();
        await Quote(api.Client, A);
        var rates = new { baseFee = 1000, perKmFee = 50, coverageKm = 15, bufferMinutes = 15, startLatitude = 18.6, startLongitude = -69.95 };
        Assert.Equal(HttpStatusCode.OK, (await api.Client.SendAsync(Request(HttpMethod.Put, "/v1/panel/rates", "Administrator", rates))).StatusCode);

        await Quote(api.Client, A);

        Assert.Equal(2, api.Travel.Calls);
    }

    // ---- TAR-09: la sesión ----

    [Fact]
    public async Task TAR_09_a_third_different_point_in_the_same_session_is_unavailable_with_limit_reached()
    {
        using var api = await Create();
        Assert.Equal("Covered", Status(await Quote(api.Client, A)));
        Assert.Equal("Covered", Status(await Quote(api.Client, B)));

        var third = await Quote(api.Client, C);

        Assert.Equal("Unavailable", Status(third));
        Assert.Equal("LimitReached", Reason(third));
        Assert.Equal(2, third.GetProperty("limit").GetInt32());
        Assert.Equal(0m, third.GetProperty("total").GetDecimal());
        Assert.Equal(2, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_a_quote_that_is_not_limited_has_no_reason_and_no_limit()
    {
        using var api = await Create();

        var quote = await Quote(api.Client, A);

        Assert.Equal(JsonValueKind.Null, quote.GetProperty("reason").ValueKind);
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("limit").ValueKind);
    }

    [Fact]
    public async Task TAR_09_the_same_point_many_times_is_one_query_and_never_reaches_the_limit()
    {
        using var api = await Create();

        for (var i = 0; i < 6; i++) Assert.Equal("Covered", Status(await Quote(api.Client, A)));

        Assert.Equal(1, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_after_the_limit_the_points_already_calculated_still_answer()
    {
        using var api = await Create();
        await Quote(api.Client, A);
        await Quote(api.Client, B);
        await Quote(api.Client, C);

        Assert.Equal("Covered", Status(await Quote(api.Client, A)));
        Assert.Equal("Covered", Status(await Quote(api.Client, B)));
        Assert.Equal(2, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_a_repair_for_a_point_past_the_limit_is_saved_without_appointment_or_charge()
    {
        using var api = await Create();
        await Quote(api.Client, A);
        await Quote(api.Client, B);

        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), null, b => { b["latitude"] = 18.46; b["longitude"] = -69.87; }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = await Json(response);
        Assert.Equal(JsonValueKind.Null, order.GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Null, order.GetProperty("appointment").ValueKind);
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        Assert.Equal(2, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_an_equipment_order_for_a_point_past_the_limit_is_saved_without_appointment_or_charge()
    {
        using var api = await Create();
        var items = new[] { Item(await NewProduct(api)) };
        await Quote(api.Client, A);
        await Quote(api.Client, B);

        var response = await PostEquipment(api.Client, EquipmentBody(null, items, b => { b["latitude"] = 18.46; b["longitude"] = -69.87; }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        Assert.Equal(2, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_the_calendar_of_a_point_past_the_limit_is_unavailable()
    {
        using var api = await Create();
        await Quote(api.Client, A);
        await Quote(api.Client, B);

        var slots = await Json(await PostSlots(api.Client, C));

        Assert.Equal("Unavailable", Status(slots));
        var hold = await Hold(api.Client, Tomorrow, "08:00", C);
        Assert.Equal(HttpStatusCode.Conflict, hold.StatusCode);
        Assert.Equal(2, api.Travel.Calls);
    }

    // ---- TAR-09: la IP ----

    [Fact]
    public async Task TAR_09_several_sessions_from_the_same_ip_calculate_up_to_four_points_and_the_fifth_is_denied_by_the_ip()
    {
        using var api = await Create();
        var sessions = Enumerable.Range(0, 5).Select(_ => api.Factory.CreateClient()).ToArray();
        var points = new[] { A, B, C, D, E };

        var answers = new List<JsonElement>();
        for (var i = 0; i < 5; i++) answers.Add(await Quote(sessions[i], points[i], "203.0.113.7"));

        Assert.All(answers.Take(4), a => Assert.Equal("Covered", Status(a)));
        Assert.Equal("Unavailable", Status(answers[4]));
        Assert.Equal("LimitReached", Reason(answers[4]));
        Assert.Equal(4, answers[4].GetProperty("limit").GetInt32());
        Assert.Equal(4, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_another_ip_has_its_own_limit()
    {
        using var api = await Create();
        for (var i = 0; i < 4; i++) await Quote(api.Factory.CreateClient(), new[] { A, B, C, D }[i], "203.0.113.7");

        var other = await Quote(api.Factory.CreateClient(), E, "203.0.113.8");

        Assert.Equal("Covered", Status(other));
    }

    [Fact]
    public async Task TAR_09_a_session_that_changes_ip_is_still_limited_by_the_session()
    {
        using var api = await Create();
        await Quote(api.Client, A, "203.0.113.7");
        await Quote(api.Client, B, "203.0.113.8");

        var third = await Quote(api.Client, C, "203.0.113.9");

        Assert.Equal("LimitReached", Reason(third));
        Assert.Equal(2, third.GetProperty("limit").GetInt32());
    }

    [Fact]
    public async Task TAR_09_the_team_looking_for_hours_for_old_orders_is_not_limited_by_the_visitor_room()
    {
        // El panel propone otra hora con las mismas horas públicas. Pasadas 24 h la caché ya no tiene el punto de la orden:
        // el cupo de una persona de afuera (2 por sesión, 4 por IP) no puede frenar al equipo, que atiende muchas órdenes desde una IP.
        using var api = await Create();
        object[] points = [A, B, C, D, E];

        foreach (var point in points)
        {
            var response = await api.Client.SendAsync(Request(HttpMethod.Post, "/v1/visits/slots", "Technician", point));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Covered", Status(await Json(response)));
        }

        // El cupo del visitante sigue intacto: sus propios puntos cuentan como siempre.
        Assert.Equal("Covered", Status(await Quote(api.Client, A)));
    }

    [Fact]
    public async Task TAR_09_a_deleted_cookie_is_a_new_session_but_the_ip_keeps_counting()
    {
        using var api = await Create();
        var first = api.Factory.CreateClient();
        await Quote(first, A, "203.0.113.7");
        await Quote(first, B, "203.0.113.7");

        var second = api.Factory.CreateClient(); // sin la cookie de la primera
        Assert.Equal("Covered", Status(await Quote(second, C, "203.0.113.7")));
        Assert.Equal("Covered", Status(await Quote(second, D, "203.0.113.7")));
        var fifth = await Quote(second, E, "203.0.113.7");

        Assert.Equal("LimitReached", Reason(fifth)); // el de la sesión nueva (2) o el de la IP (4): ya van 2 + 2
        Assert.Equal(4, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_a_forged_session_cookie_is_ignored_and_a_new_one_is_issued()
    {
        using var api = await Create();
        var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent.Create(A) };
        request.Headers.Add("Cookie", "flt_visitor=inventada.firma-falsa");

        var response = await api.Factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("flt_visitor=") && !c.StartsWith("flt_visitor=inventada"));
    }

    // ---- TAR-09: las 24 horas ----

    [Fact]
    public async Task TAR_09_after_24_hours_the_room_comes_back()
    {
        using var api = await Create();
        await Quote(api.Client, A);
        await Quote(api.Client, B);
        Assert.Equal("LimitReached", Reason(await Quote(api.Client, C)));

        api.Factory.Clock.Advance(TimeSpan.FromHours(23));
        Assert.Equal("LimitReached", Reason(await Quote(api.Client, C)));

        api.Factory.Clock.Advance(TimeSpan.FromHours(1.1));
        Assert.Equal("Covered", Status(await Quote(api.Client, C)));
        Assert.Equal(3, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_after_24_hours_the_cached_route_is_measured_again()
    {
        using var api = await Create();
        await Quote(api.Client, A);

        api.Factory.Clock.Advance(TimeSpan.FromHours(25));
        await Quote(api.Client, A);

        Assert.Equal(2, api.Travel.Calls);
    }

    // ---- TAR-09: fallos ----

    [Fact]
    public async Task TAR_09_a_failure_of_the_route_service_is_unavailable_with_no_reason_and_does_not_spend_the_room()
    {
        using var api = await Create();
        api.Travel.Fails = true;

        for (var i = 0; i < 3; i++)
        {
            var failed = await Quote(api.Client, new[] { A, B, C }[i]);
            Assert.Equal("Unavailable", Status(failed));
            Assert.Equal(JsonValueKind.Null, failed.GetProperty("reason").ValueKind);
        }

        api.Travel.Fails = false;
        Assert.Equal("Covered", Status(await Quote(api.Client, D)));
        Assert.Equal("Covered", Status(await Quote(api.Client, E)));
        Assert.Equal("LimitReached", Reason(await Quote(api.Client, new { latitude = 18.43, longitude = -69.93 })));
    }

    [Fact]
    public async Task TAR_09_a_failure_is_not_retried()
    {
        using var api = await Create();
        api.Travel.Fails = true;

        await Quote(api.Client, A);

        Assert.Equal(1, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_a_failure_is_not_cached_the_next_try_asks_again()
    {
        using var api = await Create();
        api.Travel.Fails = true;
        await Quote(api.Client, A);
        api.Travel.Fails = false;

        Assert.Equal("Covered", Status(await Quote(api.Client, A)));
        Assert.Equal(2, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_09_the_daily_limit_when_set_stops_every_visitor_as_unavailable_without_a_reason()
    {
        using var api = await Create(s => s["Travel:DailyLimit"] = "2");
        await Quote(api.Factory.CreateClient(), A);
        await Quote(api.Factory.CreateClient(), B);

        var third = await Quote(api.Factory.CreateClient(), C);

        Assert.Equal("Unavailable", Status(third));
        Assert.Equal(JsonValueKind.Null, third.GetProperty("reason").ValueKind);
        Assert.Equal(2, api.Travel.Calls);

        api.Factory.Clock.Advance(TimeSpan.FromHours(24));
        Assert.Equal("Covered", Status(await Quote(api.Factory.CreateClient(), C)));
    }

    [Fact]
    public async Task TAR_09_without_a_daily_limit_there_is_no_cap_of_our_own()
    {
        using var api = await Create(s => { s["Travel:Limits:PerSession"] = "100"; s["Travel:Limits:PerIp"] = "100"; });

        for (var i = 0; i < 12; i++) Assert.Equal("Covered", Status(await Quote(api.Client, new { latitude = 18.40 + i * 0.01, longitude = -69.90 })));
    }

    // ---- TAR-09: la cookie ----

    [Fact]
    public async Task TAR_09_the_first_calculation_issues_a_signed_http_only_cookie_of_24_hours()
    {
        using var api = await Create();

        var response = await QuoteRaw(api.Client, A);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("flt_visitor="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=86400", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"^flt_visitor=[\w-]+\.[\w-]+;", cookie);
    }

    [Fact]
    public async Task TAR_09_the_cookie_is_secure_unless_the_secure_cookies_setting_is_off()
    {
        using var api = await Create(s => s["Auth:SecureCookies"] = "true");

        var response = await QuoteRaw(api.Factory.CreateClient(), A);

        Assert.Contains("secure", Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("flt_visitor=")), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TAR_09_the_cookie_is_not_issued_again_while_the_session_is_valid()
    {
        using var api = await Create();
        await QuoteRaw(api.Client, A);

        var second = await QuoteRaw(api.Client, B);

        Assert.False(second.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("flt_visitor=")));
    }

    [Fact]
    public async Task TAR_09_a_cached_answer_does_not_issue_a_cookie()
    {
        using var api = await Create();
        await QuoteRaw(api.Factory.CreateClient(), A);

        var again = await QuoteRaw(api.Factory.CreateClient(), A);

        Assert.False(again.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("flt_visitor=")));
    }


    // El servidor de pruebas comparte una sola conexión SQLite: dos peticiones HTTP a la vez la pisan. Por eso estas dos pruebas llaman
    // al resolvedor directo (no toca la base), cada llamada con su propio ámbito, como lo haría cada petición.
    private static Task<Flt.Application.Visits.RouteLookup> Resolve(OrdersApi api, double latitude, double longitude)
    {
        var scope = api.Factory.Services.CreateScope();
        var resolver = scope.ServiceProvider.GetRequiredService<Flt.Application.Visits.IVisitRouteResolver>();
        return resolver.ResolveDoorAsync(new Flt.Application.Visits.GeoPoint(18.5, -69.85), new Flt.Application.Visits.GeoPoint(latitude, longitude), default)
            .ContinueWith(t => { scope.Dispose(); return t.Result; });
    }

    [Fact]
    public async Task TAR_09_requests_at_the_same_time_from_one_session_do_not_exceed_the_limit()
    {
        using var api = await Create();

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Resolve(api, 18.30 + i * 0.01, -69.70)));

        Assert.Equal(2, answers.Count(a => a.Route is not null));
        Assert.Equal(6, answers.Count(a => a.LimitReached && a.Limit == 2));
        Assert.Equal(2, api.Travel.Calls);
    }

    [Fact]
    public async Task TAR_08_requests_at_the_same_time_for_the_same_point_ask_the_route_service_once()
    {
        using var api = await Create();
        api.Travel.Delay = TimeSpan.FromMilliseconds(150);

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Resolve(api, 18.4861, -69.8312)));

        Assert.All(answers, a => Assert.NotNull(a.Route));
        Assert.Equal(1, api.Travel.Calls);
    }

    // ---- electrónicos ----

    [Fact]
    public async Task TAR_08_buying_electronics_asks_nothing_to_the_route_service_and_spends_no_room()
    {
        using var api = await Create();
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);

        var response = await PostStore(api.Client, StoreBody(point, [Item(phone)]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0, api.Travel.Calls);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith("flt_visitor=")));
        // el cupo de esa sesión sigue intacto
        Assert.Equal("Covered", Status(await Quote(api.Client, A)));
        Assert.Equal("Covered", Status(await Quote(api.Client, B)));
    }
}
