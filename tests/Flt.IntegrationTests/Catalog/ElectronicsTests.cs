using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Catalog;

/// <summary>TIE-06: el catálogo de electrónicos, público y del panel.</summary>
public class ElectronicsTests : CatalogTestBase
{
    private const string Seller = "Salesperson";
    private const string Shop = "/v1/products?area=Electronics";

    private static Dictionary<string, object?> Electronic(string name = "Laptop Lenovo", string usage = "New", string? condition = null, bool isActive = true,
        decimal price = 32000m, int stock = 1, string? category = "Laptop", Guid? brandId = null)
    {
        var body = Body(name, price: price, stock: stock, isActive: isActive, brandId: brandId, area: "Electronics");
        body["category"] = category;
        body["usage"] = usage;
        body["condition"] = condition;
        body["propertyTypes"] = Array.Empty<string>();
        body["description"] = "Procesador, memoria y disco";
        return body;
    }

    private static Task<HttpResponseMessage> Shopfront(Api api, string query = "") => Send(api, HttpMethod.Get, Shop + query, role: null);

    // --- reglas al guardar ---

    [Fact]
    public async Task TIE_06_a_used_electronic_without_condition_is_rejected_when_creating_editing_and_activating()
    {
        using var api = Create();

        var create = await Send(api, HttpMethod.Post, Panel, Electronic(usage: "Used"), Seller);
        var newId = IdOf(await CreateProduct(api, Electronic(isActive: false), Seller));
        var edit = await Send(api, HttpMethod.Put, $"{Panel}/{newId}", Electronic(usage: "Used", isActive: false), Seller);
        var activate = await Send(api, HttpMethod.Put, $"{Panel}/{newId}", Electronic(usage: "Used", isActive: true), Seller);

        foreach (var response in new[] { create, edit, activate })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("PRODUCTO_INVALIDO", await Code(response));
            Assert.Equal(["condition"], await Fields(response));
        }

        Assert.Equal(1, await Query(api, db => db.Products.CountAsync()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TIE_06_a_blank_condition_is_rejected(string condition)
    {
        using var api = Create();

        var response = await Send(api, HttpMethod.Post, Panel, Electronic(usage: "Used", condition: condition), Seller);

        Assert.Equal(["condition"], await Fields(response));
    }

    [Fact]
    public async Task TIE_06_a_used_electronic_with_a_condition_is_saved_and_the_panel_shows_it()
    {
        using var api = Create();

        var created = await CreateProduct(api, Electronic(usage: "Used", condition: "  Batería al 80 %, un rayón  "), Seller);

        Assert.Equal("Used", created.GetProperty("usage").GetString());
        Assert.Equal("Batería al 80 %, un rayón", created.GetProperty("condition").GetString());
        Assert.Equal("Laptops", created.GetProperty("categoryName").GetString());
    }

    [Fact]
    public async Task TIE_06_every_electronic_is_new_or_used_and_a_new_one_has_no_condition()
    {
        using var api = Create();
        var noUsage = Electronic();
        noUsage["usage"] = null;

        var missing = await Send(api, HttpMethod.Post, Panel, noUsage, Seller);
        var unknown = await Send(api, HttpMethod.Post, Panel, Electronic(usage: "Roto"), Seller);
        var newWithCondition = await Send(api, HttpMethod.Post, Panel, Electronic(usage: "New", condition: "Sin uso"), Seller);

        Assert.Equal(["usage"], await Fields(missing));
        Assert.Equal(["usage"], await Fields(unknown));
        Assert.Equal(["condition"], await Fields(newWithCondition));
    }

    [Fact]
    public async Task An_electronic_with_an_intercom_category_or_install_minutes_is_rejected_and_the_opposite_too()
    {
        using var api = Create();
        var wrongCategory = Electronic(category: "VideoIntercom");
        var minutes = Electronic();
        minutes["installMinutes"] = 30;
        var intercomWithLaptop = Body();
        intercomWithLaptop["category"] = "Laptop";

        Assert.Equal(["category"], await Fields(await Send(api, HttpMethod.Post, Panel, wrongCategory, Seller)));
        Assert.Equal(["installMinutes"], await Fields(await Send(api, HttpMethod.Post, Panel, minutes, Seller)));
        Assert.Equal(["category"], await Fields(await Send(api, HttpMethod.Post, Panel, intercomWithLaptop)));
    }

    [Theory]
    [InlineData("Salesperson", HttpStatusCode.Created)]
    [InlineData("Administrator", HttpStatusCode.Created)]
    [InlineData("Technician", HttpStatusCode.Forbidden)]
    public async Task The_panel_electronics_depend_on_the_role(string role, HttpStatusCode expected)
    {
        using var api = Create();

        Assert.Equal(expected, (await Send(api, HttpMethod.Post, Panel, Electronic(), role)).StatusCode);
        Assert.Equal(expected == HttpStatusCode.Created ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            (await Send(api, HttpMethod.Get, $"{Panel}?area=Electronics", role: role)).StatusCode);
    }

    [Fact]
    public async Task Usage_and_condition_changes_are_in_the_history()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic(), Seller));
        await Send(api, HttpMethod.Put, $"{Panel}/{id}", Electronic(usage: "Used", condition: "Un rayón"), Seller);

        var entries = await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Product" && a.EntityId == id.ToString()).ToListAsync());

        var usage = entries.Single(e => e.Action == "Updated.Usage");
        Assert.Equal(("New", "Used"), (usage.OldValue, usage.NewValue));
        Assert.Equal("Un rayón", entries.Single(e => e.Action == "Updated.Condition").NewValue);
    }

    // --- lo que ve el cliente ---

    [Fact]
    public async Task The_shop_lists_only_active_electronics_and_never_mixes_with_intercom()
    {
        using var api = Create();
        await CreateProduct(api, Electronic("Activo"), Seller);
        await CreateProduct(api, Electronic("Inactivo", isActive: false), Seller);
        await CreateProduct(api, Body("Videoportero"));

        var electronics = await Json(await Shopfront(api));
        var intercom = await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null));
        var intercomExplicit = await Json(await Send(api, HttpMethod.Get, "/v1/products?area=Intercom", role: null));

        Assert.Equal(["Activo"], Names(electronics));
        Assert.Equal(["Videoportero"], Names(intercom));
        Assert.Equal(["Videoportero"], Names(intercomExplicit));
    }

    [Fact]
    public async Task TIE_06_the_shop_filters_by_new_or_used()
    {
        using var api = Create();
        await CreateProduct(api, Electronic("Nueva"), Seller);
        await CreateProduct(api, Electronic("Usada", "Used", "Un rayón"), Seller);

        var used = await Json(await Shopfront(api, "&usage=Used"));
        var fresh = await Json(await Shopfront(api, "&usage=New"));
        var all = await Json(await Shopfront(api));

        Assert.Equal(["Usada"], Names(used));
        Assert.Equal(["Nueva"], Names(fresh));
        Assert.Equal(["Nueva", "Usada"], Names(all));
        Assert.Equal("Used", used.EnumerateArray().Single().GetProperty("usage").GetString());
        Assert.Equal(["Nueva", "Usada"], Names(await Json(await Shopfront(api, "&usage=New,Used"))));
    }

    [Fact]
    public async Task The_shop_filters_by_category_brand_price_and_text()
    {
        using var api = Create();
        var kocom = await BrandId(api, "Kocom");
        await CreateProduct(api, Electronic("Laptop barata", price: 1000m, category: "Laptop"), Seller);
        await CreateProduct(api, Electronic("iPhone", price: 9000m, category: "Mobile", brandId: kocom), Seller);
        await CreateProduct(api, Electronic("Mando", price: 3000m, category: "Accessory"), Seller);

        Assert.Equal(["iPhone"], Names(await Json(await Shopfront(api, "&category=Mobile"))));
        Assert.Equal(["Laptop barata", "Mando"], Names(await Json(await Shopfront(api, "&category=Laptop,Accessory"))));
        Assert.Equal(["iPhone"], Names(await Json(await Shopfront(api, $"&brandId={kocom}"))));
        Assert.Equal(["Mando"], Names(await Json(await Shopfront(api, "&minPrice=2000&maxPrice=3000"))));
        Assert.Equal(["Laptop barata"], Names(await Json(await Shopfront(api, "&q=barata"))));
    }

    [Fact]
    public async Task An_unknown_filter_or_area_is_a_bad_request()
    {
        using var api = Create();

        var response = await Send(api, HttpMethod.Get, "/v1/products?area=Nave&usage=Roto&category=Nave", role: null);
        var intercomCategory = await Send(api, HttpMethod.Get, "/v1/products?area=Electronics&category=VideoIntercom", role: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["area", "category", "usage"], (await Fields(response)).Order());
        Assert.Equal(["category"], await Fields(intercomCategory));
    }

    [Fact]
    public async Task The_card_shows_the_state_and_the_exact_stock_never()
    {
        using var api = Create();
        await CreateProduct(api, Electronic(stock: 4), Seller);

        var card = (await Json(await Shopfront(api))).EnumerateArray().Single();

        Assert.False(card.TryGetProperty("stock", out _));
        Assert.True(card.GetProperty("available").GetBoolean());
        Assert.False(card.GetProperty("installationIncluded").GetBoolean());
        Assert.Equal("New", card.GetProperty("usage").GetString());
        Assert.Equal("Laptops", card.GetProperty("categoryName").GetString());
        Assert.Equal("Procesador, memoria y disco", card.GetProperty("description").GetString());
    }

    [Fact]
    public async Task The_detail_of_a_used_electronic_has_its_condition_and_a_new_one_has_none()
    {
        using var api = Create();
        var used = IdOf(await CreateProduct(api, Electronic("Usada", "Used", "Batería al 80 %"), Seller));
        var fresh = IdOf(await CreateProduct(api, Electronic("Nueva"), Seller));

        var usedDetail = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{used}", role: null));
        var newDetail = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{fresh}", role: null));

        Assert.Equal("Used", usedDetail.GetProperty("usage").GetString());
        Assert.Equal("Batería al 80 %", usedDetail.GetProperty("condition").GetString());
        Assert.Equal(JsonValueKind.Null, newDetail.GetProperty("condition").ValueKind);
        Assert.False(usedDetail.GetProperty("installationIncluded").GetBoolean());
        Assert.False(usedDetail.TryGetProperty("stock", out _));
    }

    [Fact]
    public async Task The_condition_never_leaves_for_a_product_that_is_not_used()
    {
        using var api = Create();
        await CreateProduct(api, Electronic("Nueva"), Seller);
        await CreateProduct(api, Body("Videoportero"));

        var card = (await Json(await Shopfront(api))).EnumerateArray().Single();
        var intercom = (await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null))).EnumerateArray().Single();

        Assert.False(card.TryGetProperty("condition", out _));
        Assert.False(intercom.TryGetProperty("condition", out _));
    }

    [Fact]
    public async Task An_inactive_electronic_has_no_detail()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic(isActive: false), Seller));

        var response = await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("PRODUCTO_NO_ENCONTRADO", await Code(response));
    }

    [Fact]
    public async Task The_electronic_detail_shows_the_electronics_warranty_only_when_configured()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic(), Seller));

        var without = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));
        var set = await Send(api, HttpMethod.Put, "/v1/panel/warranties", new { warranties = new[] { new { type = "Electronics", days = 30, coverage = "fallas de fábrica", exclusions = (string?)null } } });
        var with = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));

        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(JsonValueKind.Null, without.GetProperty("warranty").ValueKind);
        Assert.Equal("30 días de garantía. Cubre fallas de fábrica.", with.GetProperty("warranty").GetString());
    }
}
