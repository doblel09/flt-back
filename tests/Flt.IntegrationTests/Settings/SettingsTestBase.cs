using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Settings;

/// <summary>Lo común de las pruebas de ajustes: peticiones con un rol y lectura de la base.</summary>
public abstract class SettingsTestBase
{
    protected static readonly Guid AdminId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    protected static readonly Guid TechnicianId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    protected static HttpRequestMessage Request(HttpMethod method, string url, string? role = null, Guid? user = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (role is not null) request.Headers.Add(TestAuthHandler.RoleHeader, role);
        if (user is not null) request.Headers.Add(TestAuthHandler.UserHeader, user.ToString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    protected static Task<HttpResponseMessage> AsAdmin(HttpClient client, HttpMethod method, string url, object? body = null)
        => client.SendAsync(Request(method, url, "Administrator", AdminId, body));

    protected static Task<HttpResponseMessage> AsTechnician(HttpClient client, HttpMethod method, string url, object? body = null)
        => client.SendAsync(Request(method, url, "Technician", TechnicianId, body));

    protected static async Task<JsonElement> Json(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    protected static async Task<string> Code(HttpResponseMessage response) => (await Json(response)).GetProperty("code").GetString()!;

    protected static async Task<string[]> Fields(HttpResponseMessage response)
        => (await Json(response)).GetProperty("data").GetProperty("fields").EnumerateArray().Select(e => e.GetString()!).ToArray();

    protected static async Task<T> Read<T>(ApiFactory factory, Func<FltDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<FltDbContext>());
    }

    protected static object ValidRates(decimal baseFee = 1000m, decimal perKm = 50m, int coverage = 15, int buffer = 15, double? lat = 18.4861, double? lng = -69.9312)
        => new { baseFee, perKmFee = perKm, coverageKm = coverage, bufferMinutes = buffer, startLatitude = lat, startLongitude = lng };
}
