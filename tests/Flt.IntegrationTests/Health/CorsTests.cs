using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Health;

/// <summary>El frontend vive en otro origen; solo los orígenes configurados pueden llamar a la API.</summary>
public class CorsTests
{
    private static async Task<HttpResponseMessage> RequestFrom(string origin)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/health");
        request.Headers.Add("Origin", origin);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task An_allowed_origin_receives_the_CORS_header()
    {
        var response = await RequestFrom("http://localhost:3000");

        Assert.Equal("http://localhost:3000", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task An_allowed_origin_may_send_credentials_because_the_session_lives_in_cookies()
    {
        var response = await RequestFrom("http://localhost:3000");

        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
    }

    [Fact]
    public async Task An_unknown_origin_does_not_receive_credentials_permission()
    {
        var response = await RequestFrom("https://otro-sitio.example");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task An_unknown_origin_does_not_receive_the_CORS_header()
    {
        var response = await RequestFrom("https://otro-sitio.example");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
