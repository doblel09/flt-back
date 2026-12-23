using System.Net;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Auth;

/// <summary>USR-01: primer paso (correo y contraseña) y alta del segundo paso.</summary>
public class LoginTests
{
    [Fact]
    public async Task A_user_without_a_second_step_must_enroll_it_and_gets_no_session_yet()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        var response = await app.LoginAsync(client, app.Technician);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("EnrollSecondStep", (await AuthClient.Json(response)).GetProperty("step").GetString());
        Assert.True(client.Has(AuthClient.PendingCookie));
        Assert.False(client.Has(AuthClient.AccessCookie));
        Assert.False(client.Has(AuthClient.RefreshCookie));
    }

    [Fact]
    public async Task A_user_with_a_second_step_is_asked_for_the_code_and_gets_no_session_yet()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = app.NewClient();

        var response = await app.LoginAsync(client, app.Technician);

        Assert.Equal("VerifySecondStep", (await AuthClient.Json(response)).GetProperty("step").GetString());
        Assert.False(client.Has(AuthClient.AccessCookie));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_get_exactly_the_same_answer()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        var wrongPassword = await app.LoginAsync(client, app.Technician, "Otra-Clave-Larga-12!");
        var wrongPasswordBody = await wrongPassword.Content.ReadAsStringAsync();
        var unknown = await app.LoginAsync(client, new TestUser("nadie@flt.example", "Otra-Clave-Larga-12!"));
        var unknownBody = await unknown.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(wrongPasswordBody, unknownBody);
        Assert.Contains("CREDENCIALES_INVALIDAS", unknownBody);
        Assert.Contains("incorrectos", unknownBody);
        Assert.False(client.Has(AuthClient.PendingCookie));
    }

    [Fact]
    public async Task An_inactive_user_with_the_right_password_gets_the_same_answer_as_a_wrong_password()
    {
        using var app = await AuthApp.StartAsync();
        await app.UpdateUserAsync(app.Technician, u => u.IsActive = false);
        var client = app.NewClient();

        var response = await app.LoginAsync(client, app.Technician);
        var reference = await app.LoginAsync(client, app.Salesperson, "Otra-Clave-Larga-12!");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(await reference.Content.ReadAsStringAsync(), await response.Content.ReadAsStringAsync());
        Assert.False(client.Has(AuthClient.PendingCookie));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("tecnico@flt.example", "")]
    [InlineData("", "Clave-Larga-Segura-91!")]
    public async Task Empty_fields_are_rejected_like_wrong_credentials(string email, string password)
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        var response = await client.PostAsync("/v1/auth/login", new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("CREDENCIALES_INVALIDAS", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task The_pending_step_cookie_is_http_only_secure_and_scoped_to_the_auth_routes()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        await app.LoginAsync(client, app.Technician);

        var cookie = Assert.Single(client.LastSetCookies, c => c.StartsWith("flt_pending="));
        var lower = cookie.ToLowerInvariant();
        Assert.Contains("httponly", lower);
        Assert.Contains("secure", lower);
        Assert.Contains("samesite=lax", lower);
        Assert.Contains("path=/v1/auth", lower);
        Assert.Contains("max-age=300", lower); // 5 minutos
    }

    [Fact]
    public async Task There_are_still_no_registration_routes()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        foreach (var path in new[] { "/v1/auth/register", "/v1/register", "/register", "/v1/auth/sign-up" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(path, new { email = "x@y.z", password = "Abcdef-123456!" })).StatusCode);
    }
}
