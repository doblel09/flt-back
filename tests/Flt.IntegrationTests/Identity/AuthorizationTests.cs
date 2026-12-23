using System.Net;
using System.Net.Http.Json;
using Flt.Application.Common;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Identity;

/// <summary>USR-02: los permisos se validan en el servidor.</summary>
public class AuthorizationTests
{
    private static async Task<HttpResponseMessage> Get(string path, string? role)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (role is not null) request.Headers.Add(TestAuthHandler.RoleHeader, role);
        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData("/test/intercom", "Salesperson")]
    [InlineData("/test/electronics", "Technician")]
    [InlineData("/test/administrator", "Technician")]
    [InlineData("/test/administrator", "Salesperson")]
    public async Task A_role_without_access_gets_403_with_a_fixed_code_and_a_spanish_message(string path, string role)
    {
        var response = await Get(path, role);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("ACCESO_DENEGADO", error!.Code);
        Assert.Contains("permiso", error.Message);
    }

    [Theory]
    [InlineData("/test/intercom", "Technician")]
    [InlineData("/test/electronics", "Salesperson")]
    [InlineData("/test/intercom", "Administrator")]
    [InlineData("/test/electronics", "Administrator")]
    [InlineData("/test/administrator", "Administrator")]
    public async Task A_role_with_access_gets_200(string path, string role)
    {
        var response = await Get(path, role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/test/intercom")]
    [InlineData("/test/electronics")]
    [InlineData("/test/administrator")]
    public async Task Without_a_session_it_gets_401_with_a_fixed_code(string path)
    {
        var response = await Get(path, role: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("NO_AUTENTICADO", error!.Code);
    }

    [Fact]
    public async Task An_unknown_role_name_reaches_nothing()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("/test/intercom", "Root")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("/test/electronics", "Root")).StatusCode);
    }
}
