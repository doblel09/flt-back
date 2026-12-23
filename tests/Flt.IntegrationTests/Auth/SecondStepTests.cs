using System.Net;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Auth;

/// <summary>USR-01: alta y validación del segundo paso (app autenticadora, código de un solo uso).</summary>
public class SecondStepTests
{
    private static async Task<AuthClient> PendingAsync(AuthApp app, TestUser user)
    {
        var client = app.NewClient();
        await app.LoginAsync(client, user);
        return client;
    }

    // --- alta ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Enrollment_gives_the_key_and_the_authenticator_link()
    {
        using var app = await AuthApp.StartAsync();
        var client = await PendingAsync(app, app.Technician);

        var response = await client.PostAsync("/v1/auth/second-step/enrollment");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await AuthClient.Json(response);
        var secret = body.GetProperty("secretKey").GetString()!;
        var uri = body.GetProperty("authenticatorUri").GetString()!;
        Assert.Matches("^[A-Z2-7]{16,}$", secret);
        Assert.StartsWith("otpauth://totp/", uri);
        Assert.Contains($"secret={secret}", uri);
        Assert.Contains("issuer=FLT%20Technologies", uri);
        Assert.Contains(Uri.EscapeDataString(app.Technician.Email), uri);
        Assert.False((await app.FindUserAsync(app.Technician)).TwoFactorEnabled);
    }

    [Fact]
    public async Task Confirming_enrollment_with_a_valid_code_turns_it_on_and_opens_the_session()
    {
        using var app = await AuthApp.StartAsync();
        var client = await PendingAsync(app, app.Technician);
        var enrollment = await AuthClient.Json(await client.PostAsync("/v1/auth/second-step/enrollment"));
        app.Technician.Secret = enrollment.GetProperty("secretKey").GetString();

        var response = await client.PostAsync("/v1/auth/second-step/enrollment/confirm", new { code = app.NextCode(app.Technician) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await app.FindUserAsync(app.Technician)).TwoFactorEnabled);
        Assert.True(client.Has(AuthClient.AccessCookie));
        Assert.True(client.Has(AuthClient.RefreshCookie));
        Assert.False(client.Has(AuthClient.PendingCookie));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task Confirming_enrollment_with_a_wrong_code_leaves_the_second_step_off_and_no_session()
    {
        using var app = await AuthApp.StartAsync();
        var client = await PendingAsync(app, app.Technician);
        var enrollment = await AuthClient.Json(await client.PostAsync("/v1/auth/second-step/enrollment"));
        app.Technician.Secret = enrollment.GetProperty("secretKey").GetString();

        var response = await client.PostAsync("/v1/auth/second-step/enrollment/confirm", new { code = app.WrongCode(app.Technician) });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("CODIGO_INVALIDO", await AuthClient.ErrorCode(response));
        Assert.False((await app.FindUserAsync(app.Technician)).TwoFactorEnabled);
        Assert.False(client.Has(AuthClient.AccessCookie));
        Assert.True(client.Has(AuthClient.PendingCookie)); // puede intentarlo otra vez
    }

    [Fact]
    public async Task A_user_who_already_has_the_second_step_cannot_enroll_a_new_key()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = await PendingAsync(app, app.Technician);

        var response = await client.PostAsync("/v1/auth/second-step/enrollment");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("SEGUNDO_PASO_YA_ACTIVO", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task Confirming_without_asking_for_the_key_first_is_rejected()
    {
        using var app = await AuthApp.StartAsync();
        var client = await PendingAsync(app, app.Technician);

        var response = await client.PostAsync("/v1/auth/second-step/enrollment/confirm", new { code = "123456" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False((await app.FindUserAsync(app.Technician)).TwoFactorEnabled);
    }

    // --- validación del código -------------------------------------------------------------------------

    [Fact]
    public async Task A_valid_code_opens_the_session_with_the_two_cookies_and_no_token_in_the_body()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = await PendingAsync(app, app.Technician);

        var response = await client.PostAsync("/v1/auth/second-step", new { code = app.NextCode(app.Technician) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(client.Cookies[AuthClient.AccessCookie], text);
        Assert.DoesNotContain(client.Cookies[AuthClient.RefreshCookie], text);
        Assert.False(client.Has(AuthClient.PendingCookie));
        foreach (var name in new[] { "flt_access=", "flt_refresh=" })
        {
            var cookie = Assert.Single(client.LastSetCookies, c => c.StartsWith(name)).ToLowerInvariant();
            Assert.Contains("httponly", cookie);
            Assert.Contains("secure", cookie);
            Assert.Contains("samesite=lax", cookie);
        }
    }

    [Fact]
    public async Task A_wrong_code_is_rejected_with_a_fixed_code_and_a_spanish_message()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = await PendingAsync(app, app.Technician);

        var response = await client.PostAsync("/v1/auth/second-step", new { code = app.WrongCode(app.Technician) });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await AuthClient.Json(response);
        Assert.Equal("CODIGO_INVALIDO", body.GetProperty("code").GetString());
        Assert.Contains("código", body.GetProperty("message").GetString());
        Assert.False(client.Has(AuthClient.AccessCookie));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("abcdef")]
    public async Task A_malformed_code_is_rejected(string code)
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = await PendingAsync(app, app.Technician);

        var response = await client.PostAsync("/v1/auth/second-step", new { code });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("CODIGO_INVALIDO", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task Without_the_pending_step_cookie_none_of_the_second_step_routes_work()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        foreach (var path in new[] { "/v1/auth/second-step/enrollment", "/v1/auth/second-step/enrollment/confirm", "/v1/auth/second-step" })
        {
            var response = await client.PostAsync(path, new { code = "123456" });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("SESION_INVALIDA", await AuthClient.ErrorCode(response));
        }
    }

    [Fact]
    public async Task The_pending_step_expires_after_five_minutes()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = await PendingAsync(app, app.Technician);
        var code = app.NextCode(app.Technician);

        app.Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        var response = await client.PostAsync("/v1/auth/second-step", new { code });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("SESION_INVALIDA", await AuthClient.ErrorCode(response));
    }

    [Fact]
    public async Task A_pending_step_token_is_not_a_session()
    {
        using var app = await AuthApp.StartAsync();
        var client = await PendingAsync(app, app.Technician);
        client.Cookies[AuthClient.AccessCookie] = client.Cookies[AuthClient.PendingCookie];

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/auth/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/test/intercom")).StatusCode);
    }

    [Fact]
    public async Task A_deactivated_user_cannot_finish_the_second_step()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = await PendingAsync(app, app.Technician);
        await app.UpdateUserAsync(app.Technician, u => u.IsActive = false);

        var response = await client.PostAsync("/v1/auth/second-step", new { code = app.NextCode(app.Technician) });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(client.Has(AuthClient.AccessCookie));
    }

    // --- un código no se usa dos veces -----------------------------------------------------------------

    [Fact]
    public async Task The_same_correct_code_works_once_and_fails_the_second_time()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var code = TotpCodes.CodeFor(app, app.Technician, 1);
        var first = await PendingAsync(app, app.Technician);
        var second = await PendingAsync(app, app.Technician);

        var accepted = await first.PostAsync("/v1/auth/second-step", new { code });
        var reused = await second.PostAsync("/v1/auth/second-step", new { code });

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);
        Assert.Equal("CODIGO_INVALIDO", await AuthClient.ErrorCode(reused));
        Assert.False(second.Has(AuthClient.AccessCookie));
    }

    [Fact]
    public async Task After_using_a_later_step_the_code_of_an_earlier_step_is_rejected_even_inside_the_window()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        app.Clock.Advance(TimeSpan.FromSeconds(30)); // el intervalo del alta ya está gastado
        var current = TotpCodes.CodeFor(app, app.Technician, 0);
        var next = TotpCodes.CodeFor(app, app.Technician, 1);
        var first = await PendingAsync(app, app.Technician);
        var second = await PendingAsync(app, app.Technician);

        Assert.Equal(HttpStatusCode.OK, (await first.PostAsync("/v1/auth/second-step", new { code = next })).StatusCode);
        var older = await second.PostAsync("/v1/auth/second-step", new { code = current });

        Assert.Equal(HttpStatusCode.Unauthorized, older.StatusCode);
    }

    [Fact]
    public async Task Thirty_seconds_later_the_new_code_works()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var used = await PendingAsync(app, app.Technician);
        Assert.Equal(HttpStatusCode.OK, (await used.PostAsync("/v1/auth/second-step", new { code = app.NextCode(app.Technician) })).StatusCode);

        var later = await PendingAsync(app, app.Technician);
        app.Clock.Advance(TimeSpan.FromSeconds(30));
        var response = await later.PostAsync("/v1/auth/second-step", new { code = TotpCodes.CodeFor(app, app.Technician, 0) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_code_that_confirmed_enrollment_cannot_be_used_again_in_the_second_step()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var enrollmentCode = Flt.Domain.Totp.ComputeCode(app.Technician.Secret!, app.Technician.LastStep!.Value);
        var client = await PendingAsync(app, app.Technician);

        var response = await client.PostAsync("/v1/auth/second-step", new { code = enrollmentCode });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Reusing_a_code_counts_as_a_failed_attempt_and_five_of_them_lock_the_account()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = await PendingAsync(app, app.Technician);
        var spent = Flt.Domain.Totp.ComputeCode(app.Technician.Secret!, app.Technician.LastStep!.Value);

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/v1/auth/second-step", new { code = spent })).StatusCode);

        var locked = await app.LoginAsync(app.NewClient(), app.Technician);
        Assert.Equal((HttpStatusCode)423, locked.StatusCode);
    }

    [Fact]
    public async Task The_stored_step_is_the_one_that_was_accepted()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);

        Assert.Equal(app.Technician.LastStep, (await app.FindUserAsync(app.Technician)).LastTotpStep);
    }
}

/// <summary>Atajos para pedir códigos de un intervalo cercano sin avanzar el reloj.</summary>
internal static class TotpCodes
{
    /// <summary>El código del intervalo actual (+offset), sin marcarlo como usado.</summary>
    public static string CodeFor(AuthApp app, TestUser user, int offset)
        => Flt.Domain.Totp.ComputeCode(user.Secret!, Flt.Domain.Totp.StepFor(app.Clock.UtcNow) + offset);
}
