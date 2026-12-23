using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Passwords;

/// <summary>El dominio de los enlaces sale del entorno: sin él (o con uno inválido) la API no arranca.</summary>
public class WebConfigurationTests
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
    [InlineData("www.flt.example")]
    [InlineData("/acceso")]
    [InlineData("ftp://www.flt.example")]
    public void The_api_does_not_start_without_a_valid_web_base_url(string? value)
    {
        using var factory = new ApiFactory(configure: s => s["Web:BaseUrl"] = value, useTestAuthentication: false);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Web:BaseUrl", AllMessages(error));
    }

    [Fact]
    public void A_trailing_slash_does_not_double_up_in_the_link()
    {
        using var factory = new ApiFactory(configure: s => s["Web:BaseUrl"] = "http://localhost:3000/", useTestAuthentication: false);

        Assert.NotNull(factory.CreateClient());
    }
}
