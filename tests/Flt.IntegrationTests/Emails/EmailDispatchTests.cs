using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Emails;

/// <summary>COR-01 y COR-04: el envío en segundo plano, los reintentos y los fallos finales.</summary>
public class EmailDispatchTests
{
    private static async Task<Guid> Enqueue(ApiFactory factory, EmailTemplate template = EmailTemplate.CreatePassword, string recipient = "ana@example.com")
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IEmailQueue>()
            .EnqueueAsync(template, recipient, EmailReferenceType.User, Guid.NewGuid());
    }

    private static async Task<int> RunOnce(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().RunOnceAsync();
    }

    private static async Task<OutgoingEmail> Load(ApiFactory factory, Guid id)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FltDbContext>().OutgoingEmails.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    [Fact]
    public async Task A_pending_email_is_rendered_and_sent_once()
    {
        var sender = new FakeEmailSender();
        using var factory = EmailTestApp.Create(sender);
        var id = await Enqueue(factory);

        var processed = await RunOnce(factory);
        await RunOnce(factory);

        Assert.Equal(1, processed);
        var (recipient, email) = Assert.Single(sender.Sent);
        Assert.Equal("ana@example.com", recipient);
        Assert.Contains("Crea tu contraseña", email.Subject);
        Assert.Contains("https://www.flt.example/acceso/contrasena#abc123", email.Html);
        var stored = await Load(factory, id);
        Assert.Equal(EmailStatus.Sent, stored.Status);
        Assert.Equal(1, stored.Attempts);
        Assert.NotNull(stored.SentAt);
    }

    [Fact]
    public async Task COR_04_the_provider_fails_twice_then_answers_and_the_email_arrives_once()
    {
        var sender = new FakeEmailSender();
        sender.FailNext(2, EmailFailureReason.ProviderUnavailable);
        using var factory = EmailTestApp.Create(sender);
        var id = await Enqueue(factory);

        await RunOnce(factory);
        Assert.Equal(1, (await Load(factory, id)).Attempts);
        Assert.Empty(sender.Sent);

        // Todavía no toca el siguiente intento: espera 1 minuto.
        factory.Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(0, await RunOnce(factory));
        Assert.Equal(1, sender.Calls);

        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await RunOnce(factory);
        Assert.Equal(2, (await Load(factory, id)).Attempts);

        // Después del segundo fallo, la espera es de 5 minutos.
        factory.Clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(0, await RunOnce(factory));
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunOnce(factory);

        Assert.Single(sender.Sent);
        var stored = await Load(factory, id);
        Assert.Equal(EmailStatus.Sent, stored.Status);
        Assert.Equal(3, stored.Attempts);
        Assert.Equal(3, sender.Calls);

        factory.Clock.Advance(TimeSpan.FromDays(1));
        await RunOnce(factory);
        Assert.Single(sender.Sent);
    }

    [Fact]
    public async Task COR_04_after_six_failed_attempts_it_fails_for_good_and_is_never_sent_again()
    {
        var sender = new FakeEmailSender();
        sender.FailNext(100, EmailFailureReason.AddressRejected);
        using var factory = EmailTestApp.Create(sender);
        var id = await Enqueue(factory);

        for (var i = 0; i < 6; i++)
        {
            await RunOnce(factory);
            factory.Clock.Advance(TimeSpan.FromHours(5));
        }

        var stored = await Load(factory, id);
        Assert.Equal(EmailStatus.Failed, stored.Status);
        Assert.Equal(6, stored.Attempts);
        Assert.Equal(EmailFailureReason.AddressRejected, stored.FailureReason);

        factory.Clock.Advance(TimeSpan.FromDays(7));
        Assert.Equal(0, await RunOnce(factory));
        Assert.Equal(6, sender.Calls);
    }

    [Fact]
    public async Task COR_01_a_missing_required_field_means_no_email_is_made_and_it_fails_at_once_without_retries()
    {
        var sender = new FakeEmailSender();
        var withoutLink = FakeModelProvider.CreatePassword(_ => FakeModelProvider.SampleCreatePassword(link: " "));
        using var factory = EmailTestApp.Create(sender, [withoutLink, FakeModelProvider.PasswordChanged()]);
        var id = await Enqueue(factory);

        await RunOnce(factory);

        Assert.Equal(0, sender.Calls);
        var stored = await Load(factory, id);
        Assert.Equal(EmailStatus.Failed, stored.Status);
        Assert.Equal(1, stored.Attempts);
        Assert.Equal(EmailFailureReason.MissingData, stored.FailureReason);

        factory.Clock.Advance(TimeSpan.FromDays(1));
        await RunOnce(factory);
        Assert.Equal(0, sender.Calls);
    }

    [Fact]
    public async Task COR_01_a_provider_that_cannot_build_the_model_also_fails_the_email_at_once()
    {
        var sender = new FakeEmailSender();
        var broken = FakeModelProvider.CreatePassword(_ => throw new InvalidOperationException("El usuario ya no existe."));
        using var factory = EmailTestApp.Create(sender, [broken, FakeModelProvider.PasswordChanged()]);
        var id = await Enqueue(factory);

        await RunOnce(factory);

        var stored = await Load(factory, id);
        Assert.Equal(EmailStatus.Failed, stored.Status);
        Assert.Equal(EmailFailureReason.MissingData, stored.FailureReason);
        Assert.Equal(0, sender.Calls);
    }

    [Fact]
    public async Task An_email_whose_template_has_no_model_provider_fails_at_once()
    {
        var sender = new FakeEmailSender();
        using var factory = EmailTestApp.Create(sender, [FakeModelProvider.PasswordChanged()]);
        var id = await Enqueue(factory, EmailTemplate.CreatePassword);

        await RunOnce(factory);

        var stored = await Load(factory, id);
        Assert.Equal(EmailStatus.Failed, stored.Status);
        Assert.Equal(EmailFailureReason.Unknown, stored.FailureReason);
        Assert.Equal(0, sender.Calls);
    }

    [Fact]
    public async Task An_unexpected_error_from_the_provider_counts_as_an_unknown_failure_and_is_retried()
    {
        var sender = new FakeEmailSender();
        sender.FailNext(new InvalidOperationException("boom"));
        using var factory = EmailTestApp.Create(sender);
        var id = await Enqueue(factory);

        await RunOnce(factory);

        var stored = await Load(factory, id);
        Assert.Equal(EmailStatus.Pending, stored.Status);
        Assert.Equal(EmailFailureReason.Unknown, stored.FailureReason);
        Assert.Equal(stored.LastAttemptAt!.Value.AddMinutes(1), stored.NextAttemptAt);
    }

    [Fact]
    public async Task COR_04_an_email_another_run_already_claimed_is_not_sent_twice()
    {
        var sender = new FakeEmailSender();
        using var factory = EmailTestApp.Create(sender);
        var id = await Enqueue(factory);

        using (var scope = factory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IOutgoingEmailStore>();
            var clock = scope.ServiceProvider.GetRequiredService<IClock>();
            Assert.NotNull(await store.TryClaimAsync(id, clock.UtcNow, TimeSpan.FromMinutes(5)));
            // Quien llegue después con el correo ya reservado no lo recibe.
            Assert.Null(await store.TryClaimAsync(id, clock.UtcNow, TimeSpan.FromMinutes(5)));
        }

        Assert.Equal(0, await RunOnce(factory));
        Assert.Equal(0, sender.Calls);

        // Si quien lo reservó murió a mitad del envío, pasado el plazo se retoma.
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, await RunOnce(factory));
        Assert.Single(sender.Sent);
        Assert.Equal(EmailStatus.Sent, (await Load(factory, id)).Status);
    }

    [Fact]
    public async Task Only_due_pending_emails_are_picked_up_in_order()
    {
        var sender = new FakeEmailSender();
        using var factory = EmailTestApp.Create(sender);
        await Enqueue(factory, recipient: "uno@example.com");
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await Enqueue(factory, EmailTemplate.PasswordChanged, "dos@example.com");

        await RunOnce(factory);

        Assert.Equal(["uno@example.com", "dos@example.com"], sender.Sent.Select(s => s.Recipient));
    }
}
