using System.Net;
using System.Net.Http.Json;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Agenda;

/// <summary>
/// 028.95: el tope de apartados por dirección real (APD-01 a APD-06). Las pruebas no guardan la cookie del visitante (es Secure y el servidor
/// de pruebas usa http): cada petición es una sesión nueva, que es justo lo que hace quien la evade.
/// </summary>
public class HoldAddressLimitTests : AgendaTestBase
{
    private const string Message = "Hay demasiadas horas apartadas desde tu conexión. Termina tu solicitud o intenta más tarde.";
    private const string Address = "203.0.113.5";

    private static async Task<Api> CreateWith(Action<Dictionary<string, string?>>? configure = null, int days = 8)
    {
        var api = await Create(configure: s =>
        {
            s["RateLimits:HoldsPerAddress"] = "6";
            s["RateLimits:Holds:PermitLimit"] = "20";
            s["RateLimits:Holds:WindowSeconds"] = "3600";
            configure?.Invoke(s);
        });
        for (var i = 1; i <= days; i++) await Publish(api.Client, Today.AddDays(i), ("08:00", "10:00"));
        return api;
    }

    private static async Task<HttpResponseMessage> HoldFrom(HttpClient client, string address, int dayOffset, string? declared = null, Guid? replace = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/visits/holds")
        {
            Content = JsonContent.Create(new
            {
                latitude = 18.4861, longitude = -69.8312, date = Today.AddDays(dayOffset).ToString("yyyy-MM-dd"), start = "08:00", replaceHoldId = replace,
            }),
        };
        request.Headers.Add(TestRemoteAddressFilter.Header, address);
        if (declared is not null) request.Headers.Add("CF-Connecting-IP", declared);
        return await client.SendAsync(request);
    }

    private static async Task<Guid> IdOf(HttpResponseMessage response) => Guid.Parse((await Json(response)).GetProperty("id").GetString()!);

    [Fact]
    public async Task APD_01_a_seventh_hold_from_one_address_without_cookie_is_a_429_with_the_existing_code_and_message()
    {
        using var api = await CreateWith();
        for (var i = 1; i <= 6; i++)
            Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, Address, i)).StatusCode);

        var seventh = await HoldFrom(api.Client, Address, 7);

        Assert.Equal(HttpStatusCode.TooManyRequests, seventh.StatusCode);
        var body = await Json(seventh);
        Assert.Equal("APARTADOS_DIRECCION_MAXIMOS", body.GetProperty("code").GetString());
        Assert.Equal(Message, body.GetProperty("message").GetString());
        Assert.Equal(6, await Read(api, db => db.SlotHolds.CountAsync()));
    }

    [Fact]
    public async Task APD_01_replacing_a_hold_does_not_add_up()
    {
        using var api = await CreateWith();
        Guid last = default;
        for (var i = 1; i <= 6; i++) last = await IdOf(await HoldFrom(api.Client, Address, i));

        var changed = await HoldFrom(api.Client, Address, 7, replace: last);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(6, await Read(api, db => db.SlotHolds.CountAsync()));
    }

    [Fact]
    public async Task APD_01_expired_holds_do_not_count()
    {
        using var api = await CreateWith();
        for (var i = 1; i <= 6; i++) (await HoldFrom(api.Client, Address, i)).Dispose();

        api.Factory.Clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, Address, 7)).StatusCode);
    }

    [Fact]
    public async Task APD_01_another_address_is_not_affected()
    {
        using var api = await CreateWith();
        for (var i = 1; i <= 6; i++) (await HoldFrom(api.Client, Address, i)).Dispose();
        Assert.Equal(HttpStatusCode.TooManyRequests, (await HoldFrom(api.Client, Address, 7)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, "203.0.113.6", 7)).StatusCode);
    }

    [Fact]
    public async Task APD_01_the_cap_is_per_area()
    {
        using var api = await CreateWith(s => s["RateLimits:HoldsPerAddress"] = "1");
        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, Address, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await HoldFrom(api.Client, Address, 2)).StatusCode);

        var holds = await Read(api, db => db.SlotHolds.Where(h => h.Area == Area.Intercom).CountAsync());
        Assert.Equal(1, holds);
    }

    [Fact]
    public async Task APD_02_the_row_keeps_a_keyed_hash_and_never_the_address()
    {
        using var api = await CreateWith();
        (await HoldFrom(api.Client, Address, 1)).Dispose();
        (await HoldFrom(api.Client, Address, 2)).Dispose();
        (await HoldFrom(api.Client, "203.0.113.6", 3)).Dispose();

        var hashes = await Read(api, db => db.SlotHolds.OrderBy(h => h.StartUtc).Select(h => EF.Property<string?>(h, "AddressHash")).ToListAsync());

        Assert.All(hashes, h => Assert.False(string.IsNullOrEmpty(h)));
        Assert.All(hashes, h => Assert.DoesNotContain("203.0.113", h!));
        Assert.Equal(hashes[0], hashes[1]);
        Assert.NotEqual(hashes[0], hashes[2]);
    }

    [Fact]
    public async Task APD_02_the_hash_goes_away_with_the_hold()
    {
        using var api = await CreateWith();
        var id = await IdOf(await HoldFrom(api.Client, Address, 1));

        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.DeleteAsync($"/v1/visits/holds/{id}")).StatusCode);

        Assert.Empty(await Read(api, db => db.SlotHolds.Select(h => EF.Property<string?>(h, "AddressHash")).ToListAsync()));
    }

    [Fact]
    public async Task APD_03_the_twenty_first_creation_in_an_hour_is_a_429_with_retry_after()
    {
        using var api = await CreateWith(s => s["RateLimits:HoldsPerAddress"] = "1000");
        for (var i = 0; i < 20; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await HoldFrom(api.Client, Address, 1)).StatusCode);

        var twentyFirst = await HoldFrom(api.Client, Address, 1);

        Assert.Equal(HttpStatusCode.TooManyRequests, twentyFirst.StatusCode);
        Assert.True(twentyFirst.Headers.Contains("Retry-After"));
        var body = await Json(twentyFirst);
        Assert.Equal("DEMASIADAS_SOLICITUDES", body.GetProperty("code").GetString());
        Assert.StartsWith("Hiciste muchas solicitudes. Espera", body.GetProperty("message").GetString());
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await HoldFrom(api.Client, "203.0.113.6", 1)).StatusCode);
    }

    [Fact]
    public async Task APD_04_behind_the_trusted_network_two_declared_addresses_have_separate_caps()
    {
        using var api = await CreateWith(s =>
        {
            s["RateLimits:HoldsPerAddress"] = "1";
            s["RateLimits:TrustedProxies:0"] = "10.0.0.0/8";
        });

        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, "10.1.1.1", 1, declared: "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, "10.1.1.1", 2, declared: "198.51.100.2")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await HoldFrom(api.Client, "10.1.1.1", 3, declared: "198.51.100.1")).StatusCode);
    }

    [Fact]
    public async Task APD_04_from_an_untrusted_connection_the_declared_address_is_ignored()
    {
        using var api = await CreateWith(s =>
        {
            s["RateLimits:HoldsPerAddress"] = "1";
            s["RateLimits:TrustedProxies:0"] = "10.0.0.0/8";
        });

        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, "203.0.113.9", 1, declared: "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await HoldFrom(api.Client, "203.0.113.9", 2, declared: "198.51.100.2")).StatusCode);
    }

    [Fact]
    public async Task APD_04_without_trusted_networks_the_header_is_ignored()
    {
        using var api = await CreateWith(s => s["RateLimits:HoldsPerAddress"] = "1");

        Assert.Equal(HttpStatusCode.OK, (await HoldFrom(api.Client, "10.1.1.1", 1, declared: "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await HoldFrom(api.Client, "10.1.1.1", 2, declared: "198.51.100.2")).StatusCode);
    }

    [Fact]
    public async Task APD_06_a_normal_visitor_with_a_cookie_holds_changes_and_releases_as_before()
    {
        using var api = await CreateWith(s => s["Auth:SecureCookies"] = "false");
        var first = await IdOf(await Hold(api.Client, Tomorrow, "08:00"));

        var changed = await Hold(api.Client, Tomorrow.AddDays(1), "08:00", replace: first);

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(1, await Read(api, db => db.SlotHolds.CountAsync()));
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.DeleteAsync($"/v1/visits/holds/{await IdOf(changed)}")).StatusCode);
    }
}
