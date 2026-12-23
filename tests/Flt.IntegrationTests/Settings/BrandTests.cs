using System.Net;
using Microsoft.EntityFrameworkCore;
using Flt.IntegrationTests.Support;

namespace Flt.IntegrationTests.Settings;

/// <summary>REP-06: las marcas de la lista del cliente, administradas en Ajustes.</summary>
public class BrandTests : SettingsTestBase
{
    private static async Task<string[]> Names(HttpResponseMessage response)
        => (await Json(response)).EnumerateArray().Select(b => b.GetProperty("name").GetString()!).ToArray();

    [Fact]
    public async Task REP_06_the_public_list_starts_with_Kocom_Golmar_and_Commax_and_asks_for_no_session()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/brands");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Commax", "Golmar", "Kocom"], await Names(response));
    }

    [Fact]
    public async Task REP_06_the_public_list_has_only_id_and_name_and_never_includes_Otra()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var first = (await Json(await client.GetAsync("/v1/brands"))).EnumerateArray().First();

        Assert.Equal(["id", "name"], first.EnumerateObject().Select(p => p.Name).Order());
        Assert.DoesNotContain("Otra", await Names(await client.GetAsync("/v1/brands")));
    }

    [Fact]
    public async Task REP_06_removing_a_brand_hides_it_from_the_client_but_keeps_it_in_the_panel()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var kocom = (await Json(await AsTechnician(client, HttpMethod.Get, "/v1/panel/brands"))).EnumerateArray().First(b => b.GetProperty("name").GetString() == "Kocom");

        var response = await AsTechnician(client, HttpMethod.Put, $"/v1/panel/brands/{kocom.GetProperty("id").GetGuid()}", new { name = "Kocom", isActive = false });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Commax", "Golmar"], await Names(await client.GetAsync("/v1/brands")));
        var panel = (await Json(await AsTechnician(client, HttpMethod.Get, "/v1/panel/brands"))).EnumerateArray().ToList();
        Assert.Contains(panel, b => b.GetProperty("name").GetString() == "Kocom" && !b.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task REP_06_an_inactive_brand_can_be_turned_back_on()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var golmar = (await Json(await AsTechnician(client, HttpMethod.Get, "/v1/panel/brands"))).EnumerateArray().First(b => b.GetProperty("name").GetString() == "Golmar");
        var url = $"/v1/panel/brands/{golmar.GetProperty("id").GetGuid()}";
        await AsTechnician(client, HttpMethod.Put, url, new { name = "Golmar", isActive = false });

        await AsTechnician(client, HttpMethod.Put, url, new { name = "Golmar", isActive = true });

        Assert.Contains("Golmar", await Names(await client.GetAsync("/v1/brands")));
    }

    [Fact]
    public async Task REP_06_a_new_brand_shows_up_in_the_client_list_in_alphabetical_order()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var created = await AsTechnician(client, HttpMethod.Post, "/v1/panel/brands", new { name = "  Door   Bird " });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("Door Bird", (await Json(created)).GetProperty("name").GetString());
        Assert.Equal(["Commax", "Door Bird", "Golmar", "Kocom"], await Names(await client.GetAsync("/v1/brands")));
    }

    [Theory]
    [InlineData("kocom")]
    [InlineData("  KOCOM ")]
    public async Task REP_06_a_repeated_brand_in_other_letters_is_a_conflict_and_creates_nothing(string name)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsTechnician(client, HttpMethod.Post, "/v1/panel/brands", new { name });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("MARCA_DUPLICADA", await Code(response));
        Assert.Equal(3, await Read(factory, db => db.Brands.CountAsync()));
    }

    [Theory]
    [InlineData("Otra")]
    [InlineData("otra")]
    public async Task REP_06_Otra_is_reserved_for_the_form(string name)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsTechnician(client, HttpMethod.Post, "/v1/panel/brands", new { name });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("MARCA_RESERVADA", await Code(response));
        Assert.Equal(3, await Read(factory, db => db.Brands.CountAsync()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task REP_06_a_brand_without_a_name_is_rejected_on_the_name_field(string? name)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsTechnician(client, HttpMethod.Post, "/v1/panel/brands", new { name });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("MARCA_INVALIDA", await Code(response));
        Assert.Equal(["name"], await Fields(response));
    }

    [Fact]
    public async Task REP_06_renaming_to_the_name_of_another_brand_is_a_conflict_but_keeping_its_own_is_fine()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var kocom = (await Json(await AsTechnician(client, HttpMethod.Get, "/v1/panel/brands"))).EnumerateArray().First(b => b.GetProperty("name").GetString() == "Kocom");
        var url = $"/v1/panel/brands/{kocom.GetProperty("id").GetGuid()}";

        var clash = await AsTechnician(client, HttpMethod.Put, url, new { name = "golmar", isActive = true });
        var same = await AsTechnician(client, HttpMethod.Put, url, new { name = "KOCOM", isActive = true });

        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        Assert.Equal("MARCA_DUPLICADA", await Code(clash));
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal("KOCOM", (await Json(same)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task REP_06_an_unknown_brand_is_a_404()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await AsTechnician(client, HttpMethod.Put, $"/v1/panel/brands/{Guid.NewGuid()}", new { name = "X", isActive = true });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("MARCA_NO_ENCONTRADA", await Code(response));
    }

    [Fact]
    public async Task REP_06_the_initial_brands_are_not_put_back_after_the_business_removes_one()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var kocom = (await Json(await AsTechnician(client, HttpMethod.Get, "/v1/panel/brands"))).EnumerateArray().First(b => b.GetProperty("name").GetString() == "Kocom");
        await AsTechnician(client, HttpMethod.Put, $"/v1/panel/brands/{kocom.GetProperty("id").GetGuid()}", new { name = "Kocom", isActive = false });

        await Read(factory, db => { Flt.Infrastructure.Settings.SettingsSeeder.Seed(db); return Task.FromResult(0); });

        Assert.Equal(3, await Read(factory, db => db.Brands.CountAsync()));
        Assert.Equal(["Commax", "Golmar"], await Names(await client.GetAsync("/v1/brands")));
    }

    [Fact]
    public async Task Brand_changes_are_in_the_history_with_who_and_what()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var created = await Json(await AsTechnician(client, HttpMethod.Post, "/v1/panel/brands", new { name = "Door Bird" }));
        var id = created.GetProperty("id").GetGuid().ToString();

        await AsAdmin(client, HttpMethod.Put, $"/v1/panel/brands/{id}", new { name = "Door Bird", isActive = false });

        var entries = await Read(factory, db => db.AuditEntries.Where(e => e.EntityType == "Brand" && e.EntityId == id).OrderBy(e => e.Action).ToListAsync());
        Assert.Equal(["Created", "Deactivated"], entries.Select(e => e.Action));
        Assert.Equal(TechnicianId, entries[0].UserId);
        Assert.Equal(AdminId, entries[1].UserId);
        Assert.Equal("Door Bird", entries[0].NewValue);
    }

    [Fact]
    public async Task The_panel_list_and_changes_are_for_technician_and_administrator_only()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request(HttpMethod.Get, "/v1/panel/brands"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request(HttpMethod.Get, "/v1/panel/brands", "Salesperson", Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request(HttpMethod.Post, "/v1/panel/brands", "Salesperson", Guid.NewGuid(), new { name = "X" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsTechnician(client, HttpMethod.Get, "/v1/panel/brands")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AsAdmin(client, HttpMethod.Get, "/v1/panel/brands")).StatusCode);
    }
}
