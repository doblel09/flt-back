using System.Net;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Auth;

/// <summary>USR-01: cinco intentos fallidos seguidos bloquean la cuenta 15 minutos.</summary>
public class LockoutTests
{
    private const HttpStatusCode Locked = (HttpStatusCode)423;
    private const string Wrong = "Otra-Clave-Larga-12!";

    private static async Task FailAsync(AuthApp app, AuthClient client, TestUser user, int times)
    {
        for (var i = 0; i < times; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await app.LoginAsync(client, user, Wrong)).StatusCode);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_for_the_right_password()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        await FailAsync(app, client, app.Technician, 5);
        var response = await app.LoginAsync(client, app.Technician);

        Assert.Equal(Locked, response.StatusCode);
        var body = await AuthClient.Json(response);
        Assert.Equal("CUENTA_BLOQUEADA", body.GetProperty("code").GetString());
        Assert.Contains("15 minutos", body.GetProperty("message").GetString());
        Assert.False(client.Has(AuthClient.PendingCookie));
    }

    [Fact]
    public async Task Four_wrong_passwords_do_not_lock_the_account()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        await FailAsync(app, client, app.Technician, 4);

        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(client, app.Technician)).StatusCode);
    }

    [Fact]
    public async Task The_account_opens_again_after_fifteen_minutes()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();
        await FailAsync(app, client, app.Technician, 5);

        app.Clock.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(59));
        Assert.Equal(Locked, (await app.LoginAsync(client, app.Technician)).StatusCode);

        app.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(client, app.Technician)).StatusCode);
    }

    [Fact]
    public async Task After_a_lock_ends_the_count_starts_from_zero()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();
        await FailAsync(app, client, app.Technician, 5);
        app.Clock.Advance(TimeSpan.FromMinutes(15));

        await FailAsync(app, client, app.Technician, 4);

        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(client, app.Technician)).StatusCode);
    }

    [Fact]
    public async Task Failures_are_counted_per_account()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();

        await FailAsync(app, client, app.Technician, 5);

        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(client, app.Salesperson)).StatusCode);
    }

    [Fact]
    public async Task A_complete_sign_in_resets_the_count()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = app.NewClient();
        await FailAsync(app, client, app.Technician, 4);
        await app.SignInAsync(app.Technician);

        await FailAsync(app, client, app.Technician, 4);

        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(client, app.Technician)).StatusCode);
    }

    [Fact]
    public async Task A_correct_password_alone_does_not_reset_the_count()
    {
        // Si bastara la contraseña para reiniciar el contador, quien la conozca podría probar códigos sin fin.
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = app.NewClient();
        await FailAsync(app, client, app.Technician, 3);
        await app.LoginAsync(client, app.Technician); // contraseña buena, sin código

        await FailAsync(app, client, app.Technician, 1); // 4.º fallo
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.LoginAsync(client, app.Technician, Wrong)).StatusCode); // 5.º

        Assert.Equal(Locked, (await app.LoginAsync(client, app.Technician)).StatusCode);
    }

    [Fact]
    public async Task An_unknown_email_is_never_locked()
    {
        using var app = await AuthApp.StartAsync();
        var client = app.NewClient();
        var ghost = new TestUser("nadie@flt.example", Wrong);

        for (var i = 0; i < 8; i++)
        {
            var response = await app.LoginAsync(client, ghost);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("CREDENCIALES_INVALIDAS", await AuthClient.ErrorCode(response));
        }
    }

    [Fact]
    public async Task Five_wrong_codes_in_the_second_step_also_lock_the_account()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var client = app.NewClient();
        await app.LoginAsync(client, app.Technician);

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/v1/auth/second-step", new { code = app.WrongCode(app.Technician) })).StatusCode);

        // Ya no sirve ni el código correcto, ni la contraseña.
        var correct = await client.PostAsync("/v1/auth/second-step", new { code = app.NextCode(app.Technician) });
        Assert.Equal(Locked, correct.StatusCode);
        Assert.Equal("CUENTA_BLOQUEADA", await AuthClient.ErrorCode(correct));
        Assert.Equal(Locked, (await app.LoginAsync(app.NewClient(), app.Technician)).StatusCode);
    }

    [Fact]
    public async Task A_second_step_started_before_the_lock_cannot_finish_while_locked()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var pending = app.NewClient();
        await app.LoginAsync(pending, app.Technician);

        await FailAsync(app, app.NewClient(), app.Technician, 5);
        var response = await pending.PostAsync("/v1/auth/second-step", new { code = app.NextCode(app.Technician) });

        Assert.Equal(Locked, response.StatusCode);
        Assert.False(pending.Has(AuthClient.AccessCookie));
    }
}
