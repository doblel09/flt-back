using System.Net;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Security;

/// <summary>028.9, END-04: toda respuesta de la API lleva las cabeceras de seguridad; HSTS solo si se declara HTTPS.</summary>
public class SecurityHeadersTests
{
    private static void AssertBasic(HttpResponseMessage response)
    {
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
    }

    [Fact]
    public async Task END_04_a_normal_answer_carries_the_headers()
    {
        using var factory = new ApiFactory();
        using var response = await factory.CreateClient().GetAsync("/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertBasic(response);
    }

    [Fact]
    public async Task END_04_client_errors_server_errors_and_blocks_carry_the_headers_too()
    {
        using var factory = new ApiFactory(configure: s => s["RateLimits:Public:PermitLimit"] = "50");
        var client = factory.CreateClient();

        using var notFound = await client.GetAsync("/v1/no-existe");
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        AssertBasic(notFound);

        using var unauthorized = await client.GetAsync("/v1/panel/users");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        AssertBasic(unauthorized);

        using var boom = await client.GetAsync("/test/boom");
        Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
        AssertBasic(boom);
    }

    [Fact]
    public async Task END_04_a_429_carries_the_headers()
    {
        using var factory = new ApiFactory(configure: s => s["RateLimits:Public:PermitLimit"] = "1");
        var client = factory.CreateClient();
        (await client.GetAsync("/test/open")).Dispose();

        using var blocked = await client.GetAsync("/test/open");

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        AssertBasic(blocked);
    }

    [Fact]
    public async Task END_04_with_https_declared_the_answer_carries_strict_transport_security()
    {
        using var factory = new ApiFactory(configure: s => s["Auth:SecureCookies"] = "true");
        using var response = await factory.CreateClient().GetAsync("/v1/health");

        var hsts = Assert.Single(response.Headers.GetValues("Strict-Transport-Security"));
        Assert.StartsWith("max-age=", hsts);
    }

    [Fact]
    public async Task END_04_without_https_declared_there_is_no_strict_transport_security()
    {
        using var factory = new ApiFactory(configure: s => s["Auth:SecureCookies"] = "false");
        using var response = await factory.CreateClient().GetAsync("/v1/health");

        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
        AssertBasic(response);
    }
}
