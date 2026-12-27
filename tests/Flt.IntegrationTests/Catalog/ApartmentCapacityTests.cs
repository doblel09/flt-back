using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Catalog;

/// <summary>028.7: CAP-01 (capacidad opcional de 1 a 999, solo intercomunicación), CAP-02 (panel e historial), CAP-03 (catálogo y ficha públicos) y CAP-08 (lo anterior queda sin capacidad).</summary>
public class ApartmentCapacityTests : CatalogTestBase
{
    private static Dictionary<string, object?> WithCapacity(object? capacity, string name = "Central de 40", string area = "Intercom")
    {
        var body = Body(name, area: area);
        body["apartmentCapacity"] = capacity;
        return body;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(999)]
    public async Task CAP_01_a_central_is_saved_with_its_capacity_and_the_panel_returns_it(int capacity)
    {
        using var api = Create();

        var created = await CreateProduct(api, WithCapacity(capacity));
        var read = await Json(await Send(api, HttpMethod.Get, $"{Panel}/{IdOf(created)}"));

        Assert.Equal(capacity, created.GetProperty("apartmentCapacity").GetInt32());
        Assert.Equal(capacity, read.GetProperty("apartmentCapacity").GetInt32());
        Assert.Equal(capacity, (await Query(api, db => db.Products.SingleAsync())).ApartmentCapacity);
    }

    [Fact]
    public async Task CAP_01_a_product_without_capacity_is_normal_and_is_not_a_central()
    {
        using var api = Create();

        var created = await CreateProduct(api, Body("Teléfono de pasillo"));

        Assert.Equal(JsonValueKind.Null, created.GetProperty("apartmentCapacity").ValueKind);
        Assert.Null((await Query(api, db => db.Products.SingleAsync())).ApartmentCapacity);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1000)]
    [InlineData(9999)]
    public async Task CAP_01_zero_negative_or_above_999_answers_400_on_create_and_on_edit(int capacity)
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, WithCapacity(20)));

        var create = await Send(api, HttpMethod.Post, Panel, WithCapacity(capacity, "Otra"));
        var edit = await Send(api, HttpMethod.Put, $"{Panel}/{id}", WithCapacity(capacity));

        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Contains("apartmentCapacity", await Fields(create));
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        Assert.Equal(20, (await Query(api, db => db.Products.SingleAsync())).ApartmentCapacity); // lo que había no cambió
    }

    [Fact]
    public async Task CAP_01_an_electronic_product_with_a_capacity_answers_400()
    {
        using var api = Create();

        var response = await Send(api, HttpMethod.Post, Panel, WithCapacity(10, "Tele", "Electronics"), "Salesperson");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PRODUCTO_INVALIDO", await Code(response));
        Assert.Contains("apartmentCapacity", await Fields(response));
        Assert.Empty(await Query(api, db => db.Products.ToListAsync()));
    }

    [Fact]
    public async Task CAP_02_changing_and_removing_the_capacity_are_kept_in_the_history_like_any_other_field()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, WithCapacity(null)));

        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Put, $"{Panel}/{id}", WithCapacity(40))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Put, $"{Panel}/{id}", WithCapacity(80))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Put, $"{Panel}/{id}", WithCapacity(80))).StatusCode); // sin cambio: no deja línea
        var removed = await Send(api, HttpMethod.Put, $"{Panel}/{id}", WithCapacity(null));

        Assert.Equal(JsonValueKind.Null, (await Json(removed)).GetProperty("apartmentCapacity").ValueKind);
        var entries = (await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Product" && a.EntityId == id.ToString() && a.Action == "Updated.ApartmentCapacity").ToListAsync()))
            .OrderBy(a => a.NewValue ?? "").Select(a => (a.OldValue, a.NewValue)).ToList();
        Assert.Equal([("80", null), ((string?)null, (string?)"40"), ("40", "80")], entries);
    }

    [Fact]
    public async Task CAP_03_the_public_catalog_and_the_detail_show_the_capacity_only_on_the_products_that_have_it()
    {
        using var api = Create();
        var central = IdOf(await CreateProduct(api, WithCapacity(40, "Central de 40")));
        var phone = IdOf(await CreateProduct(api, Body("Teléfono de pasillo")));

        var list = await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null));
        var centralDetail = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{central}", role: null));
        var phoneDetail = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{phone}", role: null));

        var cards = list.EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal(40, cards["Central de 40"].GetProperty("apartmentCapacity").GetInt32());
        Assert.False(cards["Teléfono de pasillo"].TryGetProperty("apartmentCapacity", out _));
        Assert.Equal(40, centralDetail.GetProperty("apartmentCapacity").GetInt32());
        Assert.False(phoneDetail.TryGetProperty("apartmentCapacity", out _));
    }

    [Fact]
    public async Task CAP_08_products_that_already_existed_have_no_capacity_and_everything_else_stays_the_same()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Body("Videoportero anterior", price: 6500m, stock: 8)));

        var panel = await Json(await Send(api, HttpMethod.Get, $"{Panel}/{id}"));
        var detail = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));

        Assert.Equal(JsonValueKind.Null, panel.GetProperty("apartmentCapacity").ValueKind);
        Assert.Equal(("Videoportero anterior", 6500m), (detail.GetProperty("name").GetString(), detail.GetProperty("price").GetDecimal()));
        Assert.False(detail.TryGetProperty("apartmentCapacity", out _));
    }
}
