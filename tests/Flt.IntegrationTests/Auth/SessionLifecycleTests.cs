using System.Net;
using Flt.Domain;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Auth;

/// <summary>USR-01: la sesión (cookies), su renovación, su cierre y la revisión en cada petición.</summary>
public class SessionLifecycleTests
{
    // --- rutas protegidas y roles ------------------------------------------------------------------------

    [Fact]
    public async Task Without_a_session_a_protected_route_answers_401_with_the_fixed_code()
    {
        using var app = await AuthApp.StartAsync();

        var response = await app.NewClient().GetAsync("/test/intercom");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("NO_AUTENTICADO", await AuthClient.ErrorCode(response));
    }

    [Theory]
    [InlineData("Technician", "/test/intercom", HttpStatusCode.OK)]
    [InlineData("Technician", "/test/electronics", HttpStatusCode.Forbidden)]
    [InlineData("Technician", "/test/administrator", HttpStatusCode.Forbidden)]
    [InlineData("Salesperson", "/test/intercom", HttpStatusCode.Forbidden)]
    [InlineData("Salesperson", "/test/electronics", HttpStatusCode.OK)]
    [InlineData("Administrator", "/test/intercom", HttpStatusCode.OK)]
    [InlineData("Administrator", "/test/electronics", HttpStatusCode.OK)]
    [InlineData("Administrator", "/test/administrator", HttpStatusCode.OK)]
    public async Task A_real_session_gets_the_access_its_role_has(string role, string path, HttpStatusCode expected)
    {
        using var app = await AuthApp.StartAsync();
        var user = role switch { "Technician" => app.Technician, "Salesperson" => app.Salesperson, _ => app.Administrator };
        await app.EnrollAsync(user);
        var client = await app.SignInAsync(user);

        var response = await client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
            Assert.Equal("ACCESO_DENEGADO", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task The_current_session_returns_the_user_without_any_secret()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);

        var response = await client.GetAsync("/v1/auth/session");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await AuthClient.Json(response);
        var user = body.GetProperty("user");
        Assert.Equal(ApiFactory.TechnicianEmail, user.GetProperty("email").GetString());
        Assert.Equal("Technician", user.GetProperty("role").GetString());
        Assert.True(user.GetProperty("isActive").GetBoolean());
        Assert.Equal(app.Clock.UtcNow.AddMinutes(15), body.GetProperty("expiresAt").GetDateTimeOffset());
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Without_a_session_the_current_session_route_answers_401()
        => Assert.Equal(HttpStatusCode.Unauthorized, (await (await AuthApp.StartAsync()).NewClient().GetAsync("/v1/auth/session")).StatusCode);

    // --- cerrar sesión -----------------------------------------------------------------------------------

    [Fact]
    public async Task Signing_out_clears_the_cookies_and_the_old_access_token_stops_working_at_once()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);
        var oldAccess = client.Cookies[AuthClient.AccessCookie];
        var oldRefresh = client.Cookies[AuthClient.RefreshCookie];

        var response = await client.DeleteAsync("/v1/auth/session");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(client.Has(AuthClient.AccessCookie));
        Assert.False(client.Has(AuthClient.RefreshCookie));

        // Quien guardó las cookies antes de salir ya no entra.
        var thief = app.NewClient();
        thief.Cookies[AuthClient.AccessCookie] = oldAccess;
        thief.Cookies[AuthClient.RefreshCookie] = oldRefresh;
        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.GetAsync("/v1/auth/session")).StatusCode);
        var refresh = await thief.PostAsync("/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Equal("SESION_INVALIDA", await AuthClient.ErrorCode(refresh));
    }

    [Fact]
    public async Task Signing_out_one_session_leaves_the_other_one_of_the_same_user_open()
    {
        using var app = await AuthApp.StartAsync();
        var first = await app.EnrollAsync(app.Technician);
        var second = await app.SignInAsync(app.Technician);

        await first.DeleteAsync("/v1/auth/session");

        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/v1/auth/session")).StatusCode);
    }

    // --- revisión en cada petición (USR-04 llega con el 005; aquí queda la base) -------------------------

    [Fact]
    public async Task Deactivating_the_user_cuts_the_open_session_immediately()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/test/intercom")).StatusCode);

        await app.UpdateUserAsync(app.Technician, u => u.IsActive = false);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/test/intercom")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/auth/session")).StatusCode);
        var refresh = await client.PostAsync("/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Reactivating_the_user_does_not_bring_a_revoked_session_back_but_a_new_sign_in_works()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        await app.UpdateUserAsync(app.Technician, u => u.IsActive = false);
        await app.UpdateUserAsync(app.Technician, u => u.IsActive = true);

        var client = await app.SignInAsync(app.Technician);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task A_role_change_invalidates_the_old_token_and_the_refresh_brings_the_new_role()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Salesperson);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/test/intercom")).StatusCode);

        await app.UpdateUserAsync(app.Salesperson, u => u.Role = Role.Technician);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/test/intercom")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/v1/auth/refresh")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/test/intercom")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/test/electronics")).StatusCode);
    }

    // --- vencimiento y renovación -----------------------------------------------------------------------

    [Fact]
    public async Task The_access_token_expires_after_fifteen_minutes_and_the_refresh_gets_a_new_one()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);

        app.Clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/auth/session")).StatusCode);

        app.Clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/auth/session")).StatusCode);

        var refresh = await client.PostAsync("/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/auth/session")).StatusCode);
        Assert.Equal(app.Clock.UtcNow.AddMinutes(15), (await AuthClient.Json(refresh)).GetProperty("expiresAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Refreshing_replaces_both_tokens_and_the_old_refresh_stops_working()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);
        var oldRefresh = client.Cookies[AuthClient.RefreshCookie];
        var oldAccess = client.Cookies[AuthClient.AccessCookie];
        app.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/v1/auth/refresh")).StatusCode);

        Assert.NotEqual(oldRefresh, client.Cookies[AuthClient.RefreshCookie]);
        Assert.NotEqual(oldAccess, client.Cookies[AuthClient.AccessCookie]);
        foreach (var name in new[] { "flt_access=", "flt_refresh=" })
        {
            var cookie = Assert.Single(client.LastSetCookies, c => c.StartsWith(name)).ToLowerInvariant();
            Assert.Contains("httponly", cookie);
            Assert.Contains("secure", cookie);
        }
    }

    [Fact]
    public async Task Reusing_a_replaced_refresh_token_revokes_the_whole_session()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);
        var stolen = client.Cookies[AuthClient.RefreshCookie];
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/v1/auth/refresh")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/auth/session")).StatusCode);

        var attacker = app.NewClient();
        attacker.Cookies[AuthClient.RefreshCookie] = stolen;
        var replay = await attacker.PostAsync("/v1/auth/refresh");

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal("SESION_INVALIDA", await AuthClient.ErrorCode(replay));
        // La sesión legítima también cayó: el refresh nuevo y el acceso nuevo ya no sirven.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/auth/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/v1/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task The_refresh_token_expires_after_seven_days_even_if_it_was_rotated()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);

        app.Clock.Advance(TimeSpan.FromDays(4));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/v1/auth/refresh")).StatusCode);
        app.Clock.Advance(TimeSpan.FromDays(3) - TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/v1/auth/refresh")).StatusCode);
        app.Clock.Advance(TimeSpan.FromSeconds(1));

        var response = await client.PostAsync("/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("SESION_INVALIDA", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task Refreshing_without_the_cookie_or_with_a_made_up_token_answers_401()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/v1/auth/refresh")).StatusCode);

        client.Cookies[AuthClient.RefreshCookie] = "inventado";
        var response = await client.PostAsync("/v1/auth/refresh");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("SESION_INVALIDA", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task A_tampered_access_token_is_rejected()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);
        var token = client.Cookies[AuthClient.AccessCookie];
        client.Cookies[AuthClient.AccessCookie] = token[..^3] + (token.EndsWith("AAA") ? "BBB" : "AAA");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task The_refresh_token_is_stored_only_as_a_hash()
    {
        using var app = await AuthApp.StartAsync();
        var client = await app.EnrollAsync(app.Technician);
        var refresh = client.Cookies[AuthClient.RefreshCookie];

        var hashes = await app.WithDbAsync(async db => (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .ToListAsync(db.Sessions.Select(s => s.RefreshTokenHash))).ToList());

        Assert.Single(hashes);
        Assert.NotEqual(refresh, hashes[0]);
        Assert.DoesNotContain(refresh, hashes[0]);
    }
}
