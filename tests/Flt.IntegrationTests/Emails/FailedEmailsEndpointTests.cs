using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Emails;

/// <summary>COR-04: un fallo final aparece en el panel, y solo lo ve el administrador.</summary>
public class FailedEmailsEndpointTests
{
    private const string Route = "/v1/panel/emails/failed";

    private static async Task Seed(ApiFactory factory, Action<FltDbContext> seed)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FltDbContext>();
        seed(db);
        await db.SaveChangesAsync();
    }

    private static OutgoingEmail Failed(DateTimeOffset at, EmailTemplate template = EmailTemplate.CreatePassword,
        string recipient = "tecnico@ejemplo.com", EmailFailureReason reason = EmailFailureReason.ProviderUnavailable)
    {
        var email = OutgoingEmail.Queue(template, recipient, EmailReferenceType.User, Guid.NewGuid(), at.AddHours(-1));
        email.FailPermanently(reason, at);
        return email;
    }

    private static HttpRequestMessage As(string? role)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Route);
        if (role is not null) request.Headers.Add(TestAuthHandler.RoleHeader, role);
        return request;
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Technician", HttpStatusCode.Forbidden)]
    [InlineData("Salesperson", HttpStatusCode.Forbidden)]
    [InlineData("Administrator", HttpStatusCode.OK)]
    public async Task Only_the_administrator_can_read_the_failed_emails(string? role, HttpStatusCode expected)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.SendAsync(As(role));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Without_failures_it_returns_an_empty_list()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var emails = await (await client.SendAsync(As("Administrator"))).Content.ReadFromJsonAsync<List<FailedEmailDto>>();

        Assert.Empty(emails!);
    }

    [Fact]
    public async Task It_shows_each_failure_with_a_plain_spanish_reason_and_its_attempts()
    {
        using var factory = new ApiFactory();
        var at = new DateTimeOffset(2026, 3, 10, 20, 32, 0, TimeSpan.Zero);
        await Seed(factory, db => db.OutgoingEmails.AddRange(
            Failed(at, EmailTemplate.CreatePassword, "tecnico@ejemplo.com", EmailFailureReason.ProviderUnavailable),
            Failed(at.AddDays(-1), EmailTemplate.PasswordChanged, "vendedor@ejemplo.com", EmailFailureReason.AddressRejected),
            Failed(at.AddDays(-2), reason: EmailFailureReason.MissingData),
            Failed(at.AddDays(-3), reason: EmailFailureReason.Unknown)));
        using var client = factory.CreateClient();

        var emails = await (await client.SendAsync(As("Administrator"))).Content.ReadFromJsonAsync<List<FailedEmailDto>>();

        Assert.Equal(
            ["El servidor de correo no respondió", "La dirección no existe", "Faltó un dato para armar el correo", "No se pudo enviar el correo"],
            emails!.Select(e => e.Reason));
        Assert.Equal(["CreatePassword", "PasswordChanged", "CreatePassword", "CreatePassword"], emails!.Select(e => e.Template));
        Assert.Equal("tecnico@ejemplo.com", emails![0].Recipient);
        Assert.Equal(1, emails[0].Attempts);
        Assert.Equal(at, emails[0].LastAttemptAt);
    }

    [Fact]
    public async Task It_lists_only_failed_emails_the_most_recent_first_and_at_most_50()
    {
        using var factory = new ApiFactory();
        var now = new DateTimeOffset(2026, 3, 10, 20, 0, 0, TimeSpan.Zero);
        await Seed(factory, db =>
        {
            for (var i = 0; i < 60; i++) db.OutgoingEmails.Add(Failed(now.AddMinutes(-i), recipient: $"p{i:D2}@ejemplo.com"));
            db.OutgoingEmails.Add(OutgoingEmail.Queue(EmailTemplate.CreatePassword, "pendiente@ejemplo.com", EmailReferenceType.User, Guid.NewGuid(), now));
            var sent = OutgoingEmail.Queue(EmailTemplate.CreatePassword, "enviado@ejemplo.com", EmailReferenceType.User, Guid.NewGuid(), now);
            sent.MarkSent(now);
            db.OutgoingEmails.Add(sent);
        });
        using var client = factory.CreateClient();

        var emails = await (await client.SendAsync(As("Administrator"))).Content.ReadFromJsonAsync<List<FailedEmailDto>>();

        Assert.Equal(50, emails!.Count);
        Assert.Equal("p00@ejemplo.com", emails[0].Recipient);
        Assert.Equal("p49@ejemplo.com", emails[^1].Recipient);
        Assert.DoesNotContain(emails, e => e.Recipient is "pendiente@ejemplo.com" or "enviado@ejemplo.com");
    }

    [Fact]
    public async Task The_response_has_only_the_agreed_fields_and_nothing_technical()
    {
        using var factory = new ApiFactory();
        await Seed(factory, db => db.OutgoingEmails.Add(Failed(DateTimeOffset.UtcNow)));
        using var client = factory.CreateClient();

        var json = await (await client.SendAsync(As("Administrator"))).Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(json);
        var properties = document.RootElement[0].EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(["attempts", "id", "lastAttemptAt", "reason", "recipient", "template"], properties);
        Assert.DoesNotContain("exception", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http", json, StringComparison.OrdinalIgnoreCase);
    }
}
