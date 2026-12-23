using System.Net;
using System.Net.Http.Json;
using Flt.Application.Common;
using Flt.Application.Health;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Health;

/// <summary>BAS-03: estado del servicio.</summary>
public class HealthEndpointTests
{
    [Fact]
    public async Task With_the_database_up_and_no_session_it_returns_200()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var health = await response.Content.ReadFromJsonAsync<HealthDto>();
        Assert.Equal("ok", health!.Status);
        Assert.Equal(TimeSpan.FromHours(-4), health.SantoDomingoTime.Offset);
    }

    [Fact]
    public async Task With_the_database_down_it_returns_503_with_a_fixed_code_and_a_spanish_message()
    {
        using var factory = new ApiFactory(databaseDown: true);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.Equal("BASE_DATOS_NO_DISPONIBLE", error!.Code);
        Assert.Contains("no está disponible", error.Message);
    }

    [Fact]
    public async Task The_old_Spanish_route_no_longer_exists()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/salud")).StatusCode);
    }

    [Fact]
    public void Each_test_gets_a_fresh_database()
    {
        using var a = new ApiFactory();
        using var b = new ApiFactory();
        using var scopeA = a.Services.CreateScope();
        using var scopeB = b.Services.CreateScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<FltDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<FltDbContext>();

        dbA.Database.ExecuteSqlRaw("CREATE TABLE test_marker (id INTEGER)");

        Assert.Equal(1, MarkerTables(dbA));
        Assert.Equal(0, MarkerTables(dbB));
    }

    private static int MarkerTables(FltDbContext db)
        => db.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE name = 'test_marker'")
            .AsEnumerable()
            .Single();
}
