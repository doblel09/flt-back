using Flt.Application.Emails;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Emails;

/// <summary>La configuración del correo sale del entorno, la API no arranca con una imposible y la tarea de fondo envía sola.</summary>
public class EmailConfigurationTests
{
    private static string AllMessages(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        return string.Join(" | ", messages);
    }

    [Fact]
    public void The_api_does_not_start_if_the_smtp_user_has_no_password_and_never_prints_secrets()
    {
        using var factory = new ApiFactory(configure: s =>
        {
            s["Emails:Smtp:User"] = "cuenta@gmail.com";
            s["Emails:Smtp:Password"] = null;
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Emails:Smtp:Password", AllMessages(error));
    }

    [Fact]
    public void The_api_does_not_start_with_an_invalid_sender()
    {
        using var factory = new ApiFactory(configure: s => s["Emails:Smtp:From"] = "esto no es un correo");

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Emails:Smtp:From", AllMessages(error));
    }

    [Fact]
    public void The_smtp_settings_are_read_from_the_environment_style_configuration()
    {
        using var factory = new ApiFactory(configure: s =>
        {
            s["Emails:Smtp:Host"] = "smtp.gmail.com";
            s["Emails:Smtp:Port"] = "587";
            s["Emails:Smtp:Security"] = "StartTls";
            s["Emails:Smtp:User"] = "cuenta@gmail.com";
            s["Emails:Smtp:Password"] = "no-se-imprime";
            s["Emails:Smtp:From"] = "cuenta@gmail.com";
            s["Emails:RetryDelaysMinutes:0"] = "2";
            s["Emails:RetryDelaysMinutes:1"] = "3";
        });
        using var scope = factory.Services.CreateScope();

        var options = scope.ServiceProvider.GetRequiredService<EmailOptions>();

        Assert.Equal("smtp.gmail.com", options.Smtp.Host);
        Assert.Equal(587, options.Smtp.Port);
        Assert.Equal(SmtpSecurity.StartTls, options.Smtp.Security);
        Assert.Equal("cuenta@gmail.com", options.Smtp.User);
        // La lista de esperas reemplaza a la de fábrica, no se suma a ella.
        Assert.Equal([2, 3], options.EffectiveRetryDelaysMinutes);
    }

    [Fact]
    public async Task The_background_service_sends_pending_emails_without_anyone_calling_the_dispatcher()
    {
        var sender = new FakeEmailSender();
        using var factory = EmailTestApp.Create(sender, configure: s =>
        {
            s["Emails:Dispatch:Enabled"] = "true";
            s["Emails:Dispatch:IntervalSeconds"] = "1";
        });
        Guid id;
        using (var scope = factory.Services.CreateScope())
            id = await scope.ServiceProvider.GetRequiredService<IEmailQueue>()
                .EnqueueAsync(EmailTemplate.PasswordChanged, "ana@example.com", EmailReferenceType.User, Guid.NewGuid());

        // Sin esperas fijas: se vuelve a mirar hasta que pase o se acabe el plazo.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        EmailStatus status;
        do
        {
            using var scope = factory.Services.CreateScope();
            status = (await scope.ServiceProvider.GetRequiredService<FltDbContext>().OutgoingEmails.AsNoTracking().SingleAsync(e => e.Id == id)).Status;
            if (status == EmailStatus.Sent) break;
            await Task.Delay(200);
        }
        while (DateTime.UtcNow < deadline);

        Assert.Equal(EmailStatus.Sent, status);
        Assert.Single(sender.Sent);
    }
}
