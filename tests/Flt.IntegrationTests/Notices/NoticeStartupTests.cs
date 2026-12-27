using Flt.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Notices;

/// <summary>AVI-04 y AVI-07: la API arranca sin dirección; con dirección exige el secreto y no la deja insegura.</summary>
public class NoticeStartupTests
{
    private const string SecretValue = "secreto-de-pruebas-0123456789-abcdef";

    private static string StartupFailure(Action<Dictionary<string, string?>> configure)
    {
        using var factory = new ApiFactory(configure: configure);
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var messages = new List<string>();
        for (var current = error; current is not null; current = current.InnerException) messages.Add(current.Message);
        return string.Join(" | ", messages);
    }

    [Fact]
    public void AVI_07_without_an_address_and_without_a_secret_the_api_starts()
    {
        using var factory = new ApiFactory();

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Fact]
    public void AVI_04_an_address_without_a_secret_stops_the_api_and_the_message_does_not_repeat_the_address()
    {
        var message = StartupFailure(s => s["Notices:WebhookUrl"] = "https://n8n.example.test/webhook/muy-secreto");

        Assert.Contains("Notices:SigningSecret", message);
        Assert.DoesNotContain("muy-secreto", message);
    }

    [Theory]
    [InlineData("corto")]
    [InlineData("cambia-esto-cambia-esto-cambia-esto")]
    public void AVI_04_a_short_or_placeholder_secret_stops_the_api(string secret)
    {
        var message = StartupFailure(s =>
        {
            s["Notices:WebhookUrl"] = "https://n8n.example.test/webhook/flt";
            s["Notices:SigningSecret"] = secret;
        });

        Assert.Contains("Notices:SigningSecret", message);
        Assert.DoesNotContain(secret + "\"", message);
    }

    [Theory]
    [InlineData("http://n8n.example.test/webhook/flt")]
    [InlineData("ftp://n8n.example.test/webhook/flt")]
    [InlineData("/webhook/flt")]
    [InlineData("https://usuario:clave@n8n.example.test/webhook/flt")]
    public void AVI_07_an_insecure_or_invalid_address_stops_the_api(string url)
    {
        var message = StartupFailure(s =>
        {
            s["Notices:WebhookUrl"] = url;
            s["Notices:SigningSecret"] = SecretValue;
        });

        Assert.Contains("Notices:WebhookUrl", message);
        Assert.DoesNotContain(SecretValue, message);
        Assert.DoesNotContain("clave@", message);
    }

    [Theory]
    [InlineData("https://n8n.example.test/webhook/flt")]
    [InlineData("http://localhost:5678/webhook/flt")]
    [InlineData("http://127.0.0.1:5678/webhook/flt")]
    [InlineData("http://n8n:5678/webhook/flt")]
    public void AVI_07_https_or_a_local_http_address_with_a_secret_starts(string url)
    {
        using var factory = new ApiFactory(configure: s =>
        {
            s["Notices:WebhookUrl"] = url;
            s["Notices:SigningSecret"] = SecretValue;
        });

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    [Theory]
    [InlineData("Notices:MaxRetryHours", "0")]
    [InlineData("Notices:RequestTimeoutSeconds", "0")]
    [InlineData("Notices:PollSeconds", "cero")]
    public void AVI_05_impossible_options_stop_the_api(string setting, string value)
        => Assert.Contains("Notices", StartupFailure(s => s[setting] = value));
}
