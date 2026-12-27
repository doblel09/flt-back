using System.Net;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Flt.IntegrationTests.Passwords;

/// <summary>USR-07 (el enlace es seguro) y USR-08 (crear la contraseña).</summary>
public class PasswordResetTests
{
    private const string NewPassword = "Nueva-Clave-Larga-77!";

    private static async Task<string> CodeOf(HttpResponseMessage response) => await AuthClient.ErrorCode(response);

    private static TestUser WithNewPassword(TestUser old, string password)
        => new(old.Email, password) { Secret = old.Secret, LastStep = old.LastStep };

    // --- USR-07 -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_valid_link_saves_the_password()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        var response = await app.SetPasswordAsync(token, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task USR_07_the_link_works_just_before_the_hour_and_not_after()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);
        var expiredToken = await app.RequestPasswordTokenAsync(app.Salesperson);

        app.Clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(HttpStatusCode.NoContent, (await app.SetPasswordAsync(token, NewPassword)).StatusCode);

        app.Clock.Advance(TimeSpan.FromMinutes(2)); // ya pasó 1 h 1 min desde que se generó
        var expired = await app.SetPasswordAsync(expiredToken, NewPassword);
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.Equal("ENLACE_INVALIDO", await CodeOf(expired));
    }

    [Fact]
    public async Task USR_07_the_expired_error_offers_to_ask_for_another_link()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);
        app.Clock.Advance(TimeSpan.FromHours(2));

        var body = await AuthClient.Json(await app.SetPasswordAsync(token, NewPassword));

        Assert.Equal("ENLACE_INVALIDO", body.GetProperty("code").GetString());
        Assert.Equal("El enlace venció o ya se usó. Pide otro.", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task USR_07_the_link_cannot_be_used_twice()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);
        Assert.Equal(HttpStatusCode.NoContent, (await app.SetPasswordAsync(token, NewPassword)).StatusCode);

        var second = await app.SetPasswordAsync(token, "Otra-Clave-Larga-88!");

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal("ENLACE_INVALIDO", await CodeOf(second));
        // La segunda contraseña no se aplicó.
        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(app.NewClient(), app.Technician, NewPassword)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("basura")]
    [InlineData("a.b.c")]
    public async Task A_missing_or_garbage_token_is_rejected(string? token)
    {
        using var app = await AuthApp.StartAsync();

        var response = await app.SetPasswordAsync(token, NewPassword);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ENLACE_INVALIDO", await CodeOf(response));
    }

    [Fact]
    public async Task A_tampered_token_or_one_from_another_user_is_rejected()
    {
        using var app = await AuthApp.StartAsync();
        var technician = await app.RequestPasswordTokenAsync(app.Technician);
        var salesperson = await app.RequestPasswordTokenAsync(app.Salesperson);
        // Se cambia un carácter del medio: el último de un base64 puede no alterar los bytes y a veces el token seguiría siendo válido.
        var middle = technician.Length / 2;
        var tampered = technician[..middle] + (technician[middle] == 'A' ? 'B' : 'A') + technician[(middle + 1)..];
        // El token del técnico con el identificador del vendedor.
        var swapped = salesperson.Split('.')[0] + "." + string.Join('.', technician.Split('.')[1..]);

        foreach (var bad in new[] { tampered, swapped })
        {
            var response = await app.SetPasswordAsync(bad, NewPassword);
            Assert.Equal("ENLACE_INVALIDO", await CodeOf(response));
        }

        // Ninguno de los dos cambió su contraseña.
        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(app.NewClient(), app.Technician)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(app.NewClient(), app.Salesperson)).StatusCode);
    }

    [Fact]
    public async Task USR_07_using_one_of_two_links_invalidates_the_other()
    {
        using var app = await AuthApp.StartAsync();
        var first = await app.RequestPasswordTokenAsync(app.Technician);
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await app.RequestPasswordTokenAsync(app.Technician);
        // Mientras nadie use ninguno, los dos valen: abrir un enlace no lo gasta.
        Assert.NotEqual(first, second);

        Assert.Equal(HttpStatusCode.NoContent, (await app.SetPasswordAsync(second, NewPassword)).StatusCode);

        Assert.Equal("ENLACE_INVALIDO", await CodeOf(await app.SetPasswordAsync(first, "Otra-Clave-Larga-88!")));
    }

    [Fact]
    public async Task A_link_does_not_work_if_the_account_was_deactivated_after_asking()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);
        await app.UpdateUserAsync(app.Technician, u => u.IsActive = false);

        var response = await app.SetPasswordAsync(token, NewPassword);

        Assert.Equal("ENLACE_INVALIDO", await CodeOf(response));
    }

    // --- USR-08 -------------------------------------------------------------------------------------------

    [Fact]
    public async Task USR_08_the_old_password_stops_working_and_the_new_one_works()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        await app.SetPasswordAsync(token, NewPassword);

        var old = await app.LoginAsync(app.NewClient(), app.Technician);
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        Assert.Equal("CREDENCIALES_INVALIDAS", await CodeOf(old));
        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(app.NewClient(), app.Technician, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task USR_08_all_open_sessions_are_closed_and_the_second_step_is_kept()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Technician);
        var phone = await app.SignInAsync(app.Technician);
        var computer = await app.SignInAsync(app.Technician);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/v1/auth/session")).StatusCode);
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        await app.SetPasswordAsync(token, NewPassword);

        foreach (var client in new[] { phone, computer })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/auth/session")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/v1/auth/refresh")).StatusCode);
        }
        // El segundo paso sigue activo: con la contraseña nueva y su código se entra.
        var signedIn = await app.SignInAsync(WithNewPassword(app.Technician, NewPassword));
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/v1/auth/session")).StatusCode);
        Assert.True((await app.FindUserAsync(app.Technician)).TwoFactorEnabled);
    }

    [Fact]
    public async Task USR_08_other_users_keep_their_sessions()
    {
        using var app = await AuthApp.StartAsync();
        await app.EnrollAsync(app.Salesperson);
        var salesperson = await app.SignInAsync(app.Salesperson);
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        await app.SetPasswordAsync(token, NewPassword);

        Assert.Equal(HttpStatusCode.OK, (await salesperson.GetAsync("/v1/auth/session")).StatusCode);
    }

    [Fact]
    public async Task USR_08_a_notice_email_is_queued_with_the_time_of_the_change_and_no_secrets()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);
        app.Clock.Advance(TimeSpan.FromMinutes(5)); // 3:05 p. m. UTC = 11:05 a. m. en Santo Domingo

        await app.SetPasswordAsync(token, NewPassword);
        await app.DispatchEmailsAsync();

        var notice = Assert.Single(app.MailTo(app.Technician.Email), e => e.Subject == "Tu contraseña cambió");
        Assert.Contains("martes 10 de marzo de 2026 a las 11:05 a. m.", notice.Text);
        Assert.DoesNotContain(NewPassword, notice.Text + notice.Html);
        Assert.DoesNotContain(token, notice.Text + notice.Html);
    }

    [Fact]
    public async Task No_notice_is_sent_when_the_change_fails()
    {
        using var app = await AuthApp.StartAsync();
        await app.SetPasswordAsync("basura", NewPassword);
        var token = await app.RequestPasswordTokenAsync(app.Technician);
        await app.SetPasswordAsync(token, "corta");

        await app.DispatchEmailsAsync();

        Assert.DoesNotContain(app.Mail.Sent, s => s.Email.Subject == "Tu contraseña cambió");
    }

    [Theory]
    [InlineData("Corta-1!", "CONTRASENA_DEBIL")]                   // 8 caracteres
    [InlineData("sin-mayusculas-123!", "CONTRASENA_DEBIL")]
    [InlineData("SIN-MINUSCULAS-123!", "CONTRASENA_DEBIL")]
    [InlineData("Sin-numeros-aqui-abc!", "CONTRASENA_DEBIL")]
    [InlineData("SinSimbolos12345abc", "CONTRASENA_DEBIL")]
    [InlineData("", "CONTRASENA_DEBIL")]
    [InlineData(null, "CONTRASENA_DEBIL")]
    public async Task USR_08_a_weak_password_is_rejected_and_the_link_keeps_working(string? password, string code)
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        var weak = await app.SetPasswordAsync(token, password, password);

        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal(code, await CodeOf(weak));
        Assert.Equal(HttpStatusCode.NoContent, (await app.SetPasswordAsync(token, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task USR_08_two_different_passwords_are_rejected_and_the_link_keeps_working()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        var response = await app.SetPasswordAsync(token, NewPassword, "Nueva-Clave-Larga-78!");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("CONTRASENAS_NO_COINCIDEN", await CodeOf(response));
        Assert.Equal(HttpStatusCode.NoContent, (await app.SetPasswordAsync(token, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task USR_08_a_twelve_character_password_with_all_kinds_is_accepted()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        Assert.Equal(HttpStatusCode.NoContent, (await app.SetPasswordAsync(token, "Abcdefgh1!xy")).StatusCode);
    }

    [Fact]
    public async Task A_locked_account_can_sign_in_again_after_the_password_is_saved()
    {
        using var app = await AuthApp.StartAsync();
        await app.UpdateUserAsync(app.Technician, u =>
        {
            u.LockoutEnd = app.Clock.UtcNow.AddMinutes(10);
            u.AccessFailedCount = 3;
        });
        Assert.Equal(HttpStatusCode.Locked, (await app.LoginAsync(app.NewClient(), app.Technician)).StatusCode);
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        await app.SetPasswordAsync(token, NewPassword);

        Assert.Equal(HttpStatusCode.OK, (await app.LoginAsync(app.NewClient(), app.Technician, NewPassword)).StatusCode);
        var user = await app.FindUserAsync(app.Technician);
        Assert.Null(user.LockoutEnd);
        Assert.Equal(0, user.AccessFailedCount);
    }

    [Fact]
    public async Task The_responses_never_contain_the_token_or_the_password()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        var ok = await app.SetPasswordAsync(token, NewPassword);
        var again = await app.SetPasswordAsync(token, NewPassword);
        var weak = await app.SetPasswordAsync(token, "corta");

        foreach (var response in new[] { ok, again, weak })
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(token, body);
            Assert.DoesNotContain(NewPassword, body);
            Assert.DoesNotContain("Set-Cookie", string.Join(';', response.Headers.Select(h => h.Key)));
        }
    }

    [Fact]
    public async Task Nothing_that_is_logged_contains_the_token_or_the_password()
    {
        var logs = new CapturingLoggerProvider();
        using var app = await AuthApp.StartAsync(configureServices: s => s.AddLogging(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        await app.SetPasswordAsync(token, NewPassword);
        await app.SetPasswordAsync(token, NewPassword);
        await app.SetPasswordAsync("basura", "corta");

        Assert.NotEmpty(logs.Messages);
        Assert.DoesNotContain(logs.Messages, m => m.Contains(token) || m.Contains(NewPassword));
    }

    [Fact]
    public async Task Both_emails_of_the_flow_arrive_in_order()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);
        await app.SetPasswordAsync(token, NewPassword);
        await app.DispatchEmailsAsync();

        Assert.Equal(["Crea tu contraseña", "Tu contraseña cambió"], app.MailTo(app.Technician.Email).Select(e => e.Subject));
        using var scope = app.Factory.Services.CreateScope();
        var statuses = await scope.ServiceProvider.GetRequiredService<FltDbContext>().OutgoingEmails.AsNoTracking().Select(e => e.Status).ToListAsync();
        Assert.All(statuses, s => Assert.Equal(EmailStatus.Sent, s));
    }
}

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _messages = [];

    public IReadOnlyList<string> Messages { get { lock (_messages) return _messages.ToList(); } }

    public ILogger CreateLogger(string categoryName) => new Capture(this);

    public void Dispose() { }

    private sealed class Capture(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = formatter(state, exception) + (exception is null ? "" : " " + exception);
            lock (owner._messages) owner._messages.Add(text);
        }
    }
}
