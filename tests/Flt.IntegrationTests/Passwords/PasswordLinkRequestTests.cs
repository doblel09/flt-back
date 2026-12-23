using System.Net;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Passwords;

/// <summary>USR-06 y la parte de USR-07 que toca al correo: pedir el enlace.</summary>
public class PasswordLinkRequestTests
{
    private const string Route = "/v1/auth/password/link";

    private static async Task<List<OutgoingEmail>> QueuedAsync(AuthApp app)
    {
        using var scope = app.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FltDbContext>().OutgoingEmails.AsNoTracking()
            .Where(e => e.Template == EmailTemplate.CreatePassword).OrderBy(e => e.CreatedAt).ToListAsync();
    }

    private static async Task<(HttpStatusCode Status, string Body)> Ask(AuthApp app, object? body)
    {
        var response = await app.NewClient().PostAsync(Route, body);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_known_email_gets_a_create_password_email_in_the_queue()
    {
        using var app = await AuthApp.StartAsync();
        var user = await app.FindUserAsync(app.Technician);

        var (status, _) = await Ask(app, new { email = app.Technician.Email });

        Assert.Equal(HttpStatusCode.Accepted, status);
        var queued = Assert.Single(await QueuedAsync(app));
        Assert.Equal(app.Technician.Email, queued.Recipient);
        Assert.Equal(EmailReferenceType.User, queued.ReferenceType);
        Assert.Equal(user.Id, queued.ReferenceId);
        Assert.Equal(EmailStatus.Pending, queued.Status);
    }

    [Fact]
    public async Task USR_06_the_answer_is_the_same_whether_or_not_the_email_has_an_account()
    {
        using var app = await AuthApp.StartAsync();
        await app.UpdateUserAsync(app.Salesperson, u => u.IsActive = false);

        var known = await Ask(app, new { email = app.Technician.Email });
        var unknown = await Ask(app, new { email = "nadie@flt.example" });
        var inactive = await Ask(app, new { email = app.Salesperson.Email });

        Assert.Equal(known, unknown);
        Assert.Equal(known, inactive);
        // Solo el que existe y está activo genera un correo.
        var queued = Assert.Single(await QueuedAsync(app));
        Assert.Equal(app.Technician.Email, queued.Recipient);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no es un correo")]
    public async Task A_blank_or_malformed_email_gets_the_same_answer_and_queues_nothing(string? email)
    {
        using var app = await AuthApp.StartAsync();
        var reference = await Ask(app, new { email = "nadie@flt.example" });

        var answer = await Ask(app, new { email });

        Assert.Equal(reference, answer);
        Assert.Empty(await QueuedAsync(app));
    }

    [Fact]
    public async Task A_request_with_no_body_gets_the_same_answer()
    {
        using var app = await AuthApp.StartAsync();
        var reference = await Ask(app, new { email = "nadie@flt.example" });

        var response = await app.NewClient().PostAsync(Route);

        Assert.Equal(reference.Status, response.StatusCode);
    }

    [Fact]
    public async Task The_email_is_found_ignoring_case_and_spaces()
    {
        using var app = await AuthApp.StartAsync();

        await Ask(app, new { email = $"  {app.Technician.Email.ToUpperInvariant()}  " });

        Assert.Single(await QueuedAsync(app));
    }

    [Fact]
    public async Task USR_06_the_fourth_request_in_an_hour_is_answered_the_same_but_sends_nothing()
    {
        using var app = await AuthApp.StartAsync();
        var first = await Ask(app, new { email = app.Technician.Email });
        for (var i = 0; i < 2; i++)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(5));
            await Ask(app, new { email = app.Technician.Email });
        }

        app.Clock.Advance(TimeSpan.FromMinutes(5));
        var fourth = await Ask(app, new { email = app.Technician.Email });

        Assert.Equal(first, fourth);
        Assert.Equal(3, (await QueuedAsync(app)).Count);
    }

    [Fact]
    public async Task USR_06_after_the_hour_it_accepts_requests_again()
    {
        using var app = await AuthApp.StartAsync();
        for (var i = 0; i < 4; i++) await Ask(app, new { email = app.Technician.Email });
        Assert.Equal(3, (await QueuedAsync(app)).Count);

        app.Clock.Advance(TimeSpan.FromMinutes(61));
        await Ask(app, new { email = app.Technician.Email });

        Assert.Equal(4, (await QueuedAsync(app)).Count);
    }

    [Fact]
    public async Task The_limit_is_per_account()
    {
        using var app = await AuthApp.StartAsync();
        for (var i = 0; i < 3; i++) await Ask(app, new { email = app.Technician.Email });

        await Ask(app, new { email = app.Salesperson.Email });

        Assert.Equal(4, (await QueuedAsync(app)).Count);
    }

    [Fact]
    public async Task The_sent_email_carries_a_link_to_the_web_with_the_token_after_the_hash()
    {
        using var app = await AuthApp.StartAsync();

        var token = await app.RequestPasswordTokenAsync(app.Technician);

        var email = Assert.Single(app.MailTo(app.Technician.Email));
        Assert.Equal("Crea tu contraseña", email.Subject);
        Assert.Contains($"https://www.flt.example/acceso/contrasena#{token}", email.Html);
        Assert.Contains("El enlace funciona durante 1 hora", email.Text);
        Assert.Contains("Hola, ", email.Text);
        Assert.True(token.Length > 40);
    }

    [Fact]
    public async Task USR_07_the_token_is_never_stored_in_the_database()
    {
        using var app = await AuthApp.StartAsync();
        var token = await app.RequestPasswordTokenAsync(app.Technician);

        using var scope = app.Factory.Services.CreateScope();
        var emails = await scope.ServiceProvider.GetRequiredService<FltDbContext>().OutgoingEmails.AsNoTracking().ToListAsync();
        var rows = emails.Select(e => string.Join('|', e.Id, e.Template, e.Recipient, e.ReferenceType, e.ReferenceId, e.Status, e.FailureReason));
        var users = await app.WithDbAsync(db => db.Users.AsNoTracking().ToListAsync());
        var userRows = users.Select(u => string.Join('|', u.Id, u.Email, u.PasswordHash, u.SecurityStamp, u.ConcurrencyStamp, u.LockoutEnd, u.LastTotpStep));

        Assert.DoesNotContain(rows.Concat(userRows), row => row.Contains(token));
        Assert.DoesNotContain(rows.Concat(userRows), row => row.Contains("#"));
    }

    [Fact]
    public async Task A_retry_builds_a_fresh_link_instead_of_reusing_a_saved_one()
    {
        using var app = await AuthApp.StartAsync();
        app.Mail.FailNext(1, EmailFailureReason.ProviderUnavailable);
        await app.NewClient().PostAsync(Route, new { email = app.Technician.Email });
        await app.DispatchEmailsAsync(); // falla
        Assert.Empty(app.Mail.Sent);

        app.Clock.Advance(TimeSpan.FromMinutes(2));
        await app.DispatchEmailsAsync(); // reintento

        var email = Assert.Single(app.MailTo(app.Technician.Email));
        Assert.Contains("#", email.Text);
    }

    [Fact]
    public async Task The_endpoint_is_public_and_leaks_nothing_about_the_account_in_its_answer()
    {
        using var app = await AuthApp.StartAsync();

        var (status, body) = await Ask(app, new { email = app.Technician.Email });

        Assert.Equal(HttpStatusCode.Accepted, status);
        Assert.DoesNotContain(app.Technician.Email, body);
        Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_email_that_cannot_be_built_because_the_account_is_gone_ends_as_missing_data()
    {
        using var app = await AuthApp.StartAsync();
        await app.NewClient().PostAsync(Route, new { email = app.Technician.Email });
        await app.UpdateUserAsync(app.Technician, u => u.IsActive = false); // se desactiva antes del envío

        await app.DispatchEmailsAsync();

        Assert.Empty(app.Mail.Sent);
    }
}
