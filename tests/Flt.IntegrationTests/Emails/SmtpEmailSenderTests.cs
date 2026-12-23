using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Emails;
using Flt.Infrastructure.Emails;
using Flt.IntegrationTests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flt.IntegrationTests.Emails;

/// <summary>El envío real por SMTP. Los de Mailpit necesitan Docker.</summary>
public class SmtpEmailSenderTests
{
    private static readonly RenderedEmail Sample = new("Asunto de prueba", "<p>Hola</p>", "Hola");

    private static SmtpEmailSender Sender(string host = "127.0.0.1", int port = 1, string from = "no-responder@flt.example")
        => new(new EmailOptions { Smtp = { Host = host, Port = port, Security = SmtpSecurity.None, From = from } }, NullLogger<SmtpEmailSender>.Instance);

    [Fact]
    public async Task A_provider_that_does_not_answer_is_reported_as_unavailable()
    {
        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => Sender().SendAsync("ana@example.com", Sample));

        Assert.Equal(EmailFailureReason.ProviderUnavailable, error.Reason);
    }

    [Theory]
    [InlineData("no es un correo")]
    [InlineData("")]
    public async Task A_recipient_that_is_not_an_address_is_rejected_before_connecting(string recipient)
    {
        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => Sender().SendAsync(recipient, Sample));

        Assert.Equal(EmailFailureReason.AddressRejected, error.Reason);
    }

    /// <summary>Envío completo contra un Mailpit real: lo que llega es lo que verá la persona.</summary>
    [Trait("Category", "Postgres")] // «Postgres» es la marca de «necesita Docker»: se omite con Category!=Postgres
    [Trait("Category", "Smtp")]
    public class AgainstMailpit : IAsyncLifetime
    {
        private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.35")
            .WithPortBinding(1025, true)
            .WithPortBinding(8025, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/livez")))
            .Build();

        public Task InitializeAsync() => _mailpit.StartAsync();

        public async Task DisposeAsync() => await _mailpit.DisposeAsync();

        private async Task<JsonDocument> LastMessage()
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}") };
            var list = await http.GetFromJsonAsync<JsonDocument>("/api/v1/messages");
            var id = list!.RootElement.GetProperty("messages")[0].GetProperty("ID").GetString();
            return (await http.GetFromJsonAsync<JsonDocument>($"/api/v1/message/{id}"))!;
        }

        [Fact]
        public async Task The_message_arrives_with_html_text_and_the_logo_inline()
        {
            var sender = Sender(_mailpit.Hostname, _mailpit.GetMappedPublicPort(1025));
            var renderer = new BlazorEmailRenderer(NullLoggerFactory.Instance);
            var email = await renderer.RenderAsync(FakeModelProvider.SampleCreatePassword());

            await sender.SendAsync("ana@example.com", email);

            using var message = await LastMessage();
            var root = message.RootElement;
            Assert.Equal("Crea tu contraseña", root.GetProperty("Subject").GetString());
            Assert.Equal("FLT Technologies", root.GetProperty("From").GetProperty("Name").GetString());
            Assert.Equal("no-responder@flt.example", root.GetProperty("From").GetProperty("Address").GetString());
            Assert.Equal("ana@example.com", root.GetProperty("To")[0].GetProperty("Address").GetString());
            Assert.Contains("cid:logo-flt", root.GetProperty("HTML").GetString());
            Assert.Contains("https://www.flt.example/acceso/contrasena#abc123", root.GetProperty("HTML").GetString());
            Assert.Contains("FLT TECHNOLOGIES", root.GetProperty("Text").GetString());
            Assert.Contains("https://www.flt.example/acceso/contrasena#abc123", root.GetProperty("Text").GetString());

            var logo = Assert.Single(root.GetProperty("Inline").EnumerateArray());
            Assert.Equal("logo-flt", logo.GetProperty("ContentID").GetString());
            Assert.Equal("image/png", logo.GetProperty("ContentType").GetString());
            Assert.True(logo.GetProperty("Size").GetInt32() > 1000);
            Assert.Equal(0, root.GetProperty("Attachments").GetArrayLength());
        }

        [Fact]
        public async Task A_message_without_the_logo_reference_carries_no_inline_image()
        {
            var sender = Sender(_mailpit.Hostname, _mailpit.GetMappedPublicPort(1025));

            await sender.SendAsync("ana@example.com", Sample);

            using var message = await LastMessage();
            Assert.Equal(0, message.RootElement.GetProperty("Inline").GetArrayLength());
        }
    }
}
