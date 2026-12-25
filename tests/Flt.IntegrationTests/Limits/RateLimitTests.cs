using System.Net;
using System.Text.Json;
using Flt.IntegrationTests.Passwords;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flt.IntegrationTests.Limits;

/// <summary>LIM-01 a LIM-04: cuánto puede usar la API cada persona.</summary>
public class RateLimitTests
{
    private static ApiFactory Factory(Dictionary<string, string?>? settings = null, CapturingLoggerProvider? logs = null)
        => new(configure: s =>
        {
            if (settings is null) return;
            foreach (var (key, value) in settings) s[key] = value;
        }, configureServices: logs is null ? null : services => services.AddLogging(b => b.AddProvider(logs)));

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, HttpMethod method, string url, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(method, url);
        foreach (var (name, value) in headers)
            request.Headers.TryAddWithoutValidation(name, value);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static Task<HttpStatusCode> VisitorGet(HttpClient c, string ip, string url = "/test/open", params (string, string)[] more)
        => SendAsync(c, HttpMethod.Get, url, [(TestRemoteAddressFilter.Header, ip), .. more]);

    private static Task<HttpStatusCode> AccountGet(HttpClient c, Guid account, string ip = "198.51.100.1")
        => SendAsync(c, HttpMethod.Get, "/test/intercom",
            (TestAuthHandler.RoleHeader, "Administrator"), (TestAuthHandler.UserHeader, account.ToString()), (TestRemoteAddressFilter.Header, ip));

    // --- LIM-01: cada quien tiene su propio límite --------------------------------------------------

    [Fact]
    public async Task LIM_01_panel_limits_are_counted_per_account_even_from_the_same_address()
    {
        using var factory = Factory(new() { ["RateLimits:Panel:PermitLimit"] = "3" });
        var client = factory.CreateClient();
        var (ana, luis) = (Guid.NewGuid(), Guid.NewGuid());

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, await AccountGet(client, ana));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AccountGet(client, ana));

        Assert.Equal(HttpStatusCode.OK, await AccountGet(client, luis)); // misma dirección, otra cuenta
    }

    [Fact]
    public async Task LIM_01_the_same_account_is_counted_together_from_different_addresses()
    {
        using var factory = Factory(new() { ["RateLimits:Panel:PermitLimit"] = "2" });
        var client = factory.CreateClient();
        var ana = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.OK, await AccountGet(client, ana, "198.51.100.1"));
        Assert.Equal(HttpStatusCode.OK, await AccountGet(client, ana, "198.51.100.2"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AccountGet(client, ana, "198.51.100.3"));
    }

    [Fact]
    public async Task LIM_01_web_limits_are_counted_per_visitor()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "3" });
        var client = factory.CreateClient();

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, await VisitorGet(client, "203.0.113.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "203.0.113.1"));

        Assert.Equal(HttpStatusCode.OK, await VisitorGet(client, "203.0.113.2"));
    }

    [Fact]
    public async Task LIM_01_a_visitor_over_the_limit_does_not_block_a_signed_in_account_on_the_same_address()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "1" });
        var client = factory.CreateClient();

        await VisitorGet(client, "203.0.113.1");
        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "203.0.113.1"));

        Assert.Equal(HttpStatusCode.OK, await AccountGet(client, Guid.NewGuid(), "203.0.113.1"));
    }

    [Fact]
    public async Task LIM_01_the_old_chatbot_client_header_without_a_key_does_not_split_the_count()
    {
        // Hasta 006 la cabecera elegía el contador; desde 027 solo vale con una clave válida (ver ChatbotRateLimitTests).
        using var factory = Factory(new() { ["RateLimits:Chatbot:PermitLimit"] = "2" });
        var client = factory.CreateClient();
        static Task<HttpStatusCode> Ask(HttpClient c, string conversationClient)
            => SendAsync(c, HttpMethod.Post, "/test/chatbot", ("X-Chatbot-Client", conversationClient), ("X-Conversation-Id", conversationClient), (TestRemoteAddressFilter.Header, "192.0.2.10"));

        Assert.Equal(HttpStatusCode.OK, await Ask(client, "cliente-a"));
        Assert.Equal(HttpStatusCode.OK, await Ask(client, "cliente-b"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Ask(client, "cliente-c")); // todo es un solo visitante

        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Post, "/test/chatbot", ("X-Chatbot-Client", "cliente-a"), (TestRemoteAddressFilter.Header, "192.0.2.11")));
    }

    // --- LIM-02: pasar el límite no pierde datos ----------------------------------------------------

    [Fact]
    public async Task LIM_02_the_sixth_order_in_an_hour_gets_429_with_the_wait_time()
    {
        using var factory = Factory();
        var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Post, "/test/orders", (TestRemoteAddressFilter.Header, "203.0.113.5")));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/test/orders");
        request.Headers.Add(TestRemoteAddressFilter.Header, "203.0.113.5");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var retryAfter = int.Parse(response.Headers.GetValues("Retry-After").Single());
        Assert.InRange(retryAfter, 1, 3600);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("DEMASIADAS_SOLICITUDES", body.GetProperty("code").GetString());
        Assert.Contains("Espera", body.GetProperty("message").GetString());
        Assert.Equal(retryAfter, body.GetProperty("data").GetProperty("retryAfterSeconds").GetInt32());
    }

    [Fact]
    public async Task LIM_02_once_the_window_passes_the_visitor_can_try_again()
    {
        using var factory = Factory(new() { ["RateLimits:Orders:PermitLimit"] = "1", ["RateLimits:Orders:WindowSeconds"] = "1" });
        var client = factory.CreateClient();
        (string, string) ip = (TestRemoteAddressFilter.Header, "203.0.113.6");

        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Post, "/test/orders", ip));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(client, HttpMethod.Post, "/test/orders", ip));

        await Task.Delay(TimeSpan.FromMilliseconds(1300));

        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Post, "/test/orders", ip));
    }

    [Fact]
    public async Task LIM_02_a_named_limit_does_not_use_up_the_visitors_general_one_and_the_other_way_around()
    {
        using var factory = Factory(new() { ["RateLimits:Orders:PermitLimit"] = "1" });
        var client = factory.CreateClient();
        (string, string) ip = (TestRemoteAddressFilter.Header, "203.0.113.7");

        await SendAsync(client, HttpMethod.Post, "/test/orders", ip);
        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(client, HttpMethod.Post, "/test/orders", ip));

        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Get, "/test/open", ip)); // otras rutas siguen
    }

    // --- LIM-03: un visitante no puede hacerse pasar por otro ---------------------------------------

    [Fact]
    public async Task LIM_03_through_the_tunnel_each_declared_address_is_its_own_visitor()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "2", ["RateLimits:TrustedProxies:0"] = "10.0.0.0/8" });
        var client = factory.CreateClient();
        (string, string) Cf(string ip) => ("CF-Connecting-IP", ip);

        await VisitorGet(client, "10.1.1.1", more: Cf("203.0.113.1"));
        await VisitorGet(client, "10.1.1.1", more: Cf("203.0.113.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "10.1.1.1", more: Cf("203.0.113.1")));

        Assert.Equal(HttpStatusCode.OK, await VisitorGet(client, "10.1.1.1", more: Cf("203.0.113.2")));
    }

    [Fact]
    public async Task LIM_03_outside_the_tunnel_an_invented_address_is_ignored()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "2", ["RateLimits:TrustedProxies:0"] = "10.0.0.0/8" });
        var client = factory.CreateClient();

        // Quien no viene del túnel no puede cambiar de identidad inventando una dirección en cada petición.
        Assert.Equal(HttpStatusCode.OK, await VisitorGet(client, "198.51.100.9", more: ("CF-Connecting-IP", "1.1.1.1")));
        Assert.Equal(HttpStatusCode.OK, await VisitorGet(client, "198.51.100.9", more: ("CF-Connecting-IP", "2.2.2.2")));
        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "198.51.100.9", more: ("CF-Connecting-IP", "3.3.3.3")));
    }

    [Fact]
    public async Task LIM_03_without_trusted_addresses_nobody_can_declare_one()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "1" });
        var client = factory.CreateClient();

        await VisitorGet(client, "10.1.1.1", more: ("CF-Connecting-IP", "1.1.1.1"));

        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "10.1.1.1", more: ("CF-Connecting-IP", "2.2.2.2")));
    }

    [Fact]
    public async Task LIM_03_a_header_that_is_not_an_address_counts_as_the_tunnel_itself()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "1", ["RateLimits:TrustedProxies:0"] = "10.0.0.0/8" });
        var client = factory.CreateClient();

        await VisitorGet(client, "10.1.1.1", more: ("CF-Connecting-IP", "no-es-direccion"));

        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "10.1.1.1", more: ("CF-Connecting-IP", "tampoco")));
    }

    // --- LIM-04: los límites se ajustan sin programar -----------------------------------------------

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LIM_04_the_limit_comes_from_the_configuration(int limit)
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = limit.ToString() });
        var client = factory.CreateClient();

        for (var i = 0; i < limit; i++)
            Assert.Equal(HttpStatusCode.OK, await VisitorGet(client, "203.0.113.20"));

        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "203.0.113.20"));
    }

    [Theory]
    [InlineData("RateLimits:Panel:PermitLimit", "0")]
    [InlineData("RateLimits:Public:WindowSeconds", "-1")]
    [InlineData("RateLimits:Orders:PermitLimit", "cero")]
    [InlineData("RateLimits:TrustedProxies:0", "esto no es red")]
    public void LIM_04_an_impossible_limit_or_a_bad_trusted_address_stops_the_api(string setting, string value)
    {
        using var factory = Factory(new() { [setting] = value });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var messages = new List<string>();
        for (var current = error; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        Assert.Contains("RateLimits", string.Join(" | ", messages));
    }

    [Fact]
    public async Task LIM_04_every_block_is_logged_without_secrets()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = Factory(new() { ["RateLimits:Orders:PermitLimit"] = "1" }, logs);
        var client = factory.CreateClient();
        (string, string) ip = (TestRemoteAddressFilter.Header, "203.0.113.30");

        await SendAsync(client, HttpMethod.Post, "/test/orders", ip, ("Cookie", "flt_access=VALOR-SECRETO"));
        await SendAsync(client, HttpMethod.Post, "/test/orders", ip, ("Cookie", "flt_access=VALOR-SECRETO"));

        var blocked = Assert.Single(logs.Messages, m => m.Contains("límite"));
        Assert.Contains("Orders", blocked);
        Assert.Contains("visitante", blocked);
        Assert.Contains("203.0.113.30", blocked);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("VALOR-SECRETO"));
    }

    [Fact]
    public async Task LIM_04_a_blocked_account_is_logged_by_account_and_a_chatbot_request_without_a_key_by_visitor()
    {
        var logs = new CapturingLoggerProvider();
        using var factory = Factory(new() { ["RateLimits:Panel:PermitLimit"] = "1", ["RateLimits:Chatbot:PermitLimit"] = "1" }, logs);
        var client = factory.CreateClient();
        var account = Guid.NewGuid();

        await AccountGet(client, account);
        await AccountGet(client, account);
        await SendAsync(client, HttpMethod.Post, "/test/chatbot", ("X-Chatbot-Client", "conv-1"), (TestRemoteAddressFilter.Header, "192.0.2.50"));
        await SendAsync(client, HttpMethod.Post, "/test/chatbot", ("X-Chatbot-Client", "conv-2"), (TestRemoteAddressFilter.Header, "192.0.2.50"));

        Assert.Contains(logs.Messages, m => m.Contains("límite") && m.Contains("Panel") && m.Contains("cuenta") && m.Contains(account.ToString()));
        Assert.Contains(logs.Messages, m => m.Contains("límite") && m.Contains("Chatbot") && m.Contains("visitante") && m.Contains("192.0.2.50"));
        Assert.DoesNotContain(logs.Messages, m => m.Contains("conv-1") || m.Contains("conv-2"));
    }

    // --- lo que nunca se limita ---------------------------------------------------------------------

    [Fact]
    public async Task The_health_check_and_cors_preflight_are_never_limited()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "1" });
        var client = factory.CreateClient();
        (string, string) ip = (TestRemoteAddressFilter.Header, "203.0.113.40");

        await VisitorGet(client, "203.0.113.40");
        Assert.Equal(HttpStatusCode.TooManyRequests, await VisitorGet(client, "203.0.113.40"));

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Get, "/v1/health", ip));
        for (var i = 0; i < 3; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests,
                await SendAsync(client, HttpMethod.Options, "/test/open", ip, ("Origin", "http://localhost:3000"), ("Access-Control-Request-Method", "GET")));
    }

    [Fact]
    public async Task A_blocked_response_still_carries_the_cors_headers_so_the_browser_can_read_it()
    {
        using var factory = Factory(new() { ["RateLimits:Public:PermitLimit"] = "1" });
        var client = factory.CreateClient();
        using var first = new HttpRequestMessage(HttpMethod.Get, "/test/open");
        first.Headers.Add("Origin", "http://localhost:3000");
        await client.SendAsync(first);

        using var second = new HttpRequestMessage(HttpMethod.Get, "/test/open");
        second.Headers.Add("Origin", "http://localhost:3000");
        using var response = await client.SendAsync(second);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("http://localhost:3000", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
    }

    // --- el acceso y el enlace de contraseña tienen su propio límite --------------------------------

    [Fact]
    public async Task Login_attempts_have_their_own_limit_per_visitor()
    {
        using var app = await AuthApp.StartAsync(s => s["RateLimits:AuthAttempts:PermitLimit"] = "2");
        var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.LoginAsync(client, app.Technician, "Otra-Clave-Mal-2026!")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.LoginAsync(client, app.Salesperson, "Otra-Clave-Mal-2026!")).StatusCode);

        var blocked = await app.LoginAsync(client, app.Administrator, "Otra-Clave-Mal-2026!");

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("DEMASIADAS_SOLICITUDES", await AuthClient.ErrorCode(blocked));
    }

    [Fact]
    public async Task The_second_step_code_has_the_same_limit_so_it_cannot_be_guessed()
    {
        using var app = await AuthApp.StartAsync(s => s["RateLimits:AuthAttempts:PermitLimit"] = "5");
        await app.EnrollAsync(app.Technician); // gasta 2: contraseña y confirmación
        var client = app.NewClient();
        await app.LoginAsync(client, app.Technician); // 3

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/v1/auth/second-step", new { code = "000000" })).StatusCode); // 4
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/v1/auth/second-step", new { code = "111111" })).StatusCode); // 5

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/v1/auth/second-step", new { code = "222222" })).StatusCode);
    }

    [Fact]
    public async Task Asking_for_a_password_link_has_its_own_limit_and_a_blocked_request_sends_nothing()
    {
        using var app = await AuthApp.StartAsync(s => s["RateLimits:PasswordLink:PermitLimit"] = "2");
        var client = app.NewClient();

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync("/v1/auth/password/link", new { email = app.Technician.Email })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync("/v1/auth/password/link", new { email = app.Salesperson.Email })).StatusCode);

        var blocked = await client.PostAsync("/v1/auth/password/link", new { email = app.Administrator.Email });

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        await app.DispatchEmailsAsync();
        Assert.Empty(app.MailTo(app.Administrator.Email));
    }

    [Fact]
    public async Task Saving_a_password_with_a_guessed_token_is_limited_too()
    {
        using var app = await AuthApp.StartAsync(s => s["RateLimits:AuthAttempts:PermitLimit"] = "2");
        var client = app.NewClient();
        var body = new { token = "adivinado", newPassword = "Clave-Nueva-Larga-2026!", confirmPassword = "Clave-Nueva-Larga-2026!" };

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/v1/auth/password", body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/v1/auth/password", body)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PutAsync("/v1/auth/password", body)).StatusCode);
    }
}
