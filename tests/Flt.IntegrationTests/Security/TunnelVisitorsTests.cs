using System.Net;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Security;

/// <summary>028.9, END-01: tras el túnel cada visitante tiene su propio límite, y la red del túnel puede venir de .env como una lista separada por comas.</summary>
public class TunnelVisitorsTests
{
    private const string Gateway = "172.30.88.1";

    private static ApiFactory Factory(string trusted, int publicLimit = 2)
        => new(configure: s =>
        {
            s["RateLimits:Public:PermitLimit"] = publicLimit.ToString();
            s["RateLimits:TrustedProxies:0"] = trusted; // así llega desde el compose: un solo valor con una o varias redes
        });

    private static async Task<HttpStatusCode> Get(HttpClient client, string remote, string? declared)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/test/open");
        request.Headers.Add(TestRemoteAddressFilter.Header, remote);
        if (declared is not null) request.Headers.Add("CF-Connecting-IP", declared);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Theory]
    [InlineData("172.30.88.1")]
    [InlineData("172.30.88.0/24")]
    [InlineData("10.0.0.0/8,172.30.88.1")]
    [InlineData(" 10.0.0.0/8 , 172.30.88.0/24 ")]
    public async Task END_01_through_the_configured_network_two_visitors_have_separate_limits(string trusted)
    {
        using var factory = Factory(trusted);
        var client = factory.CreateClient();

        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, await Get(client, Gateway, "203.0.113.10"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Get(client, Gateway, "203.0.113.10"));

        Assert.Equal(HttpStatusCode.OK, await Get(client, Gateway, "203.0.113.11")); // otra persona, otro límite
    }

    [Fact]
    public async Task END_01_from_an_address_that_is_not_the_tunnel_the_declared_address_is_ignored()
    {
        using var factory = Factory("10.0.0.0/8,172.30.88.1");
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await Get(client, "198.51.100.9", "203.0.113.20"));
        Assert.Equal(HttpStatusCode.OK, await Get(client, "198.51.100.9", "203.0.113.21"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Get(client, "198.51.100.9", "203.0.113.22")); // cuenta la dirección real
    }

    [Theory]
    [InlineData("")]
    [InlineData(" , ")]
    public async Task END_01_an_empty_value_from_the_compose_means_no_trusted_network_and_the_api_still_starts(string trusted)
    {
        using var factory = Factory(trusted);
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await Get(client, Gateway, "203.0.113.10"));
        Assert.Equal(HttpStatusCode.OK, await Get(client, Gateway, "203.0.113.11"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Get(client, Gateway, "203.0.113.12")); // la cabecera no vale: todos son la puerta de enlace
    }

    [Fact]
    public void END_01_a_bad_network_inside_the_list_still_stops_the_api()
    {
        using var factory = Factory("10.0.0.0/8,esto no es red");

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var messages = new List<string>();
        for (var current = error; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        Assert.Contains("RateLimits:TrustedProxies", string.Join(" | ", messages));
    }
}
