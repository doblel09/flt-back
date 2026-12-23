using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Auth;

/// <summary>La clave de firma de los tokens sale del entorno y la API no arranca sin una clave buena.</summary>
public class AuthConfigurationTests
{
    private static string AllMessages(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        return string.Join(" | ", messages);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("demasiado-corta-123")]
    [InlineData("cambia-esto-cambia-esto-cambia-esto-cambia-esto")]
    public void The_api_does_not_start_without_a_strong_signing_key_and_never_prints_it(string? signingKey)
    {
        using var factory = new ApiFactory(configure: s => s["Auth:SigningKey"] = signingKey, useTestAuthentication: false);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Auth:SigningKey", AllMessages(error));
        if (!string.IsNullOrEmpty(signingKey)) Assert.DoesNotContain(signingKey, error.ToString());
    }

    [Fact]
    public void A_long_key_is_accepted()
    {
        using var factory = new ApiFactory(useTestAuthentication: false);

        using var client = factory.CreateClient();
    }
}
