using System.Net;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Pickup;

/// <summary>TIE-08: cada punto de recogida tiene una ubicación en el mapa, obligatoria, que define solo el administrador.</summary>
public class PickupLocationTests : PickupTestBase
{
    private static object Body(double? latitude = Latitude, double? longitude = Longitude, string name = "Punto de prueba", bool? isActive = null)
        => new { name, address = "Calle Ficticia 123", hourlyCapacity = 2, isActive, latitude, longitude };

    private const string Url = "/v1/panel/pickup-points";

    /// <summary>Un punto anterior al cambio: se inserta directo, sin ubicación.</summary>
    private static async Task<Guid> LegacyPoint(ApiFactory factory, string name = "Punto antiguo")
    {
        var id = Guid.NewGuid();
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(factory.Services);
        var db = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Flt.Infrastructure.Persistence.FltDbContext>(scope.ServiceProvider);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO PickupPoints (Id, Name, Address, HourlyCapacity, IsActive) VALUES ({id}, {name}, {"Calle Ficticia 9"}, {2}, {true})");
        return id;
    }

    [Fact]
    public async Task A_point_with_a_valid_location_is_saved_and_the_public_list_returns_it()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Post, Url, Body(18.5, -69.75));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await Json(response);
        Assert.Equal((18.5, -69.75), (created.GetProperty("latitude").GetDouble(), created.GetProperty("longitude").GetDouble()));
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal((18.5, -69.75), await Read(factory, async db => { var p = await db.PickupPoints.SingleAsync(); return (p.Latitude!.Value, p.Longitude!.Value); }));
        await Publish(client, id, 1, Block("09:00", "10:00"));
        var entry = Assert.Single((await Json(await client.GetAsync("/v1/pickup-points"))).EnumerateArray());
        Assert.Equal((18.5, -69.75), (entry.GetProperty("latitude").GetDouble(), entry.GetProperty("longitude").GetDouble()));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(18.5, null)]
    [InlineData(null, -69.8)]
    [InlineData(90.01, -69.8)]
    [InlineData(-90.01, -69.8)]
    [InlineData(18.5, 180.01)]
    [InlineData(18.5, -180.01)]
    public async Task A_missing_half_or_out_of_range_location_is_a_400_and_saves_nothing(double? latitude, double? longitude)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await CreatePoint(client, "Existente");
        var history = await Read(factory, db => db.AuditEntries.CountAsync());

        var create = await AsAdmin(client, HttpMethod.Post, Url, Body(latitude, longitude));
        var update = await AsAdmin(client, HttpMethod.Put, $"{Url}/{id}", Body(latitude, longitude, "Cambiado"));

        foreach (var response in new[] { create, update })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("PUNTO_INVALIDO", await Code(response));
            var fields = await Fields(response);
            Assert.Subset(new HashSet<string> { "latitude", "longitude" }, fields.ToHashSet());
            if (latitude is null or > 90 or < -90) Assert.Contains("latitude", fields);
            if (longitude is null or > 180 or < -180) Assert.Contains("longitude", fields);
        }

        Assert.Equal(1, await Read(factory, db => db.PickupPoints.CountAsync()));
        Assert.Equal("Existente", await Read(factory, db => db.PickupPoints.Select(p => p.Name).SingleAsync()));
        Assert.Equal(history, await Read(factory, db => db.AuditEntries.CountAsync()));
    }

    [Theory]
    [InlineData(90, 180)]
    [InlineData(-90, -180)]
    [InlineData(0, 0)]
    public async Task The_edges_of_the_range_are_valid(double latitude, double longitude)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Post, Url, Body(latitude, longitude));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Only_the_administrator_creates_or_edits_points_and_nothing_changes_for_the_others()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await CreatePoint(client, "Existente");

        foreach (var send in new Func<HttpMethod, string, object?, Task<HttpResponseMessage>>[]
                 { (m, u, b) => AsSalesperson(client, m, u, b), (m, u, b) => AsTechnician(client, m, u, b) })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await send(HttpMethod.Post, Url, Body(10, 10, "Intruso"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await send(HttpMethod.Put, $"{Url}/{id}", Body(10, 10, "Intruso"))).StatusCode);
        }

        Assert.Equal((1, "Existente", Latitude), await Read(factory, async db => (await db.PickupPoints.CountAsync(), await db.PickupPoints.Select(p => p.Name).SingleAsync(), await db.PickupPoints.Select(p => p.Latitude!.Value).SingleAsync())));
    }

    [Fact]
    public async Task A_point_from_before_the_change_is_listed_everywhere_without_coordinates_and_without_failing()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await LegacyPoint(factory);
        await Publish(client, id, 1, Block("09:00", "10:00"));

        var panel = Assert.Single((await Json(await AsAdmin(client, HttpMethod.Get, Url))).EnumerateArray());
        var pub = await client.GetAsync("/v1/pickup-points");
        var entry = Assert.Single((await Json(pub)).EnumerateArray());

        Assert.Equal(HttpStatusCode.OK, pub.StatusCode);
        Assert.Equal(JsonValueKindNull, (panel.GetProperty("latitude").ValueKind, panel.GetProperty("longitude").ValueKind));
        Assert.Equal(JsonValueKindNull, (entry.GetProperty("latitude").ValueKind, entry.GetProperty("longitude").ValueKind));
        Assert.Equal("Punto antiguo", entry.GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/v1/pickup-points/{id}/hours")).StatusCode);
    }

    private static readonly (System.Text.Json.JsonValueKind, System.Text.Json.JsonValueKind) JsonValueKindNull = (System.Text.Json.JsonValueKind.Null, System.Text.Json.JsonValueKind.Null);

    [Fact]
    public async Task Saving_an_old_point_requires_the_location_even_to_change_only_the_capacity_or_the_state()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await LegacyPoint(factory);

        var capacityOnly = await AsAdmin(client, HttpMethod.Put, $"{Url}/{id}", new { name = "Punto antiguo", address = "Calle Ficticia 9", hourlyCapacity = 7 });
        var deactivate = await AsAdmin(client, HttpMethod.Put, $"{Url}/{id}", new { name = "Punto antiguo", address = "Calle Ficticia 9", hourlyCapacity = 2, isActive = false });

        foreach (var response in new[] { capacityOnly, deactivate })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("PUNTO_INVALIDO", await Code(response));
            Assert.Equal(["latitude", "longitude"], await Fields(response));
        }

        Assert.Equal((2, true), await Read(factory, async db => { var p = await db.PickupPoints.SingleAsync(); return (p.HourlyCapacity, p.IsActive); }));

        var complete = await AsAdmin(client, HttpMethod.Put, $"{Url}/{id}", Body(18.49, -69.9, "Punto antiguo"));
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.Equal(18.49, (await Json(complete)).GetProperty("latitude").GetDouble());
    }

    [Fact]
    public async Task The_salesperson_manages_hours_of_an_old_point_without_a_location()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await LegacyPoint(factory);

        var response = await Publish(client, id, 1, Block("09:00", "11:00"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["09:00-11:00"], await BlocksOf(client, id, 1));
        Assert.Null(await Read(factory, db => db.PickupPoints.Select(p => p.Latitude).SingleAsync()));
    }

    [Fact]
    public async Task Changing_the_location_leaves_a_history_entry_and_the_salesperson_hours_stay()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await CreatePoint(client);
        await Publish(client, id, 1, Block("09:00", "10:00"));

        await AsAdmin(client, HttpMethod.Put, $"{Url}/{id}", Body(18.6, -69.7));

        Assert.Equal(["09:00-10:00"], await BlocksOf(client, id, 1));
        var entry = await Read(factory, db => db.AuditEntries.SingleAsync(e => e.EntityType == "PickupPoint" && e.Action == "Updated.Location"));
        Assert.Equal(AdminId, entry.UserId);
    }
}
