using System.Net;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Pickup;

/// <summary>Los puntos de recogida en el panel (solo el administrador): crear, listar, cambiar, validar y dejar historial.</summary>
public class PickupPointsPanelTests : PickupTestBase
{
    private static object Body(string? name = "Punto de prueba", string? address = "Calle Ficticia 123", int? capacity = 2, bool? isActive = null, double? latitude = Latitude, double? longitude = Longitude)
        => new { name, address, hourlyCapacity = capacity, isActive, latitude, longitude };

    [Fact]
    public async Task There_are_no_points_at_the_start()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Get, "/v1/panel/pickup-points");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await Json(response)).EnumerateArray());
        Assert.Equal(0, await Read(factory, db => db.PickupPoints.CountAsync()));
    }

    [Fact]
    public async Task The_administrator_creates_a_point_that_starts_active()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Post, "/v1/panel/pickup-points", Body("  Punto Ficticio ", " Calle 1 ", 4));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var point = await Json(response);
        Assert.Equal("Punto Ficticio", point.GetProperty("name").GetString());
        Assert.Equal("Calle 1", point.GetProperty("address").GetString());
        Assert.Equal(4, point.GetProperty("hourlyCapacity").GetInt32());
        Assert.True(point.GetProperty("isActive").GetBoolean());
        var list = await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/pickup-points"));
        Assert.Equal(point.GetProperty("id").GetGuid(), Assert.Single(list.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task The_panel_list_includes_inactive_points_in_name_order()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await CreatePoint(client, "Zeta");
        await CreatePoint(client, "Alfa", active: false);

        var list = await Json(await AsAdmin(client, HttpMethod.Get, "/v1/panel/pickup-points"));

        Assert.Equal(["Alfa", "Zeta"], list.EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal([false, true], list.EnumerateArray().Select(p => p.GetProperty("isActive").GetBoolean()));
    }

    [Fact]
    public async Task Changing_a_point_updates_it_and_keeps_its_state_when_none_is_sent()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await CreatePoint(client);

        var response = await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", Body("Otro nombre", "Otra calle 5", 6));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var point = await Json(response);
        Assert.Equal(("Otro nombre", "Otra calle 5", 6, true), (point.GetProperty("name").GetString(), point.GetProperty("address").GetString(), point.GetProperty("hourlyCapacity").GetInt32(), point.GetProperty("isActive").GetBoolean()));
    }

    [Fact]
    public async Task Removing_a_point_deactivates_it_and_keeps_it()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await CreatePoint(client);

        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", Body(isActive: false));

        Assert.False(await Read(factory, db => db.PickupPoints.Where(p => p.Id == id).Select(p => p.IsActive).SingleAsync()));
    }

    [Theory]
    [InlineData(null, "Calle 1", 2, "name")]
    [InlineData("   ", "Calle 1", 2, "name")]
    [InlineData("Punto", "", 2, "address")]
    [InlineData("Punto", null, 2, "address")]
    [InlineData("Punto", "Calle 1", 0, "hourlyCapacity")]
    [InlineData("Punto", "Calle 1", -1, "hourlyCapacity")]
    [InlineData("Punto", "Calle 1", null, "hourlyCapacity")]
    public async Task An_invalid_point_is_a_400_with_the_fields_and_saves_nothing(string? name, string? address, int? capacity, string field)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await CreatePoint(client, "Existente");
        var history = await Read(factory, db => db.AuditEntries.CountAsync());

        var create = await AsAdmin(client, HttpMethod.Post, "/v1/panel/pickup-points", Body(name, address, capacity));
        var update = await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", Body(name, address, capacity));

        foreach (var response in new[] { create, update })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("PUNTO_INVALIDO", await Code(response));
            Assert.Contains(field, await Fields(response));
        }

        Assert.Equal(1, await Read(factory, db => db.PickupPoints.CountAsync()));
        Assert.Equal(history, await Read(factory, db => db.AuditEntries.CountAsync()));
        Assert.Equal("Existente", await Read(factory, db => db.PickupPoints.Select(p => p.Name).SingleAsync()));
    }

    [Fact]
    public async Task Several_wrong_fields_are_all_reported()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Post, "/v1/panel/pickup-points", Body("", "", 0));

        Assert.Equal(["name", "address", "hourlyCapacity"], await Fields(response));
    }

    [Fact]
    public async Task Changing_a_point_that_does_not_exist_is_a_404()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{Guid.NewGuid()}", Body());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("PUNTO_NO_ENCONTRADO", await Code(response));
    }

    [Fact]
    public async Task Point_changes_are_in_the_history_field_by_field_with_who()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var created = await Json(await AsAdmin(client, HttpMethod.Post, "/v1/panel/pickup-points", Body("Punto A", "Calle 1", 2)));
        var id = created.GetProperty("id").GetGuid().ToString();

        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", Body("Punto B", "Calle 1", 5, isActive: false));
        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", Body("Punto B", "Calle 9", 5, isActive: true));
        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", Body("Punto B", "Calle 9", 5)); // sin cambios: sin historial

        var entries = await Read(factory, db => db.AuditEntries.Where(e => e.EntityType == "PickupPoint" && e.EntityId == id).ToListAsync());
        Assert.Equal(["Activated", "Created", "Deactivated", "Updated.Address", "Updated.HourlyCapacity", "Updated.Name"], entries.Select(e => e.Action).Order());
        Assert.All(entries, e => Assert.Equal(AdminId, e.UserId));
        var byAction = entries.ToDictionary(e => e.Action);
        Assert.Equal(("Punto A", "Punto B"), (byAction["Updated.Name"].OldValue, byAction["Updated.Name"].NewValue));
        Assert.Equal(("2", "5"), (byAction["Updated.HourlyCapacity"].OldValue, byAction["Updated.HourlyCapacity"].NewValue));
        Assert.Equal(("Calle 1", "Calle 9"), (byAction["Updated.Address"].OldValue, byAction["Updated.Address"].NewValue));
    }

    [Fact]
    public async Task Only_the_administrator_changes_points_and_the_salesperson_can_read_the_list()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var id = await CreatePoint(client);
        var urls = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Get, "/v1/panel/pickup-points", null),
            (HttpMethod.Post, "/v1/panel/pickup-points", Body()),
            (HttpMethod.Put, $"/v1/panel/pickup-points/{id}", Body()),
        };

        foreach (var (method, url, body) in urls)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(method, url, body: body))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await AsTechnician(client, method, url, body)).StatusCode);
            Assert.Equal(method == HttpMethod.Get ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await AsSalesperson(client, method, url, body)).StatusCode);
            Assert.True((await AsAdmin(client, method, url, body)).IsSuccessStatusCode);
        }
    }
}
