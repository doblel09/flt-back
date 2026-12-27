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
        decimal price = 32000m, int stock = 1, string? category = "Laptop", Guid? brandId = null, string? brandName = null)
    {
        var body = Body(name, price: price, stock: stock, isActive: isActive, brandId: brandId, area: "Electronics");
        if (brandName is not null) body["brandName"] = brandName;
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
        await CreateProduct(api, Electronic("Laptop barata", price: 1000m, category: "Laptop"), Seller);
        await CreateProduct(api, Electronic("iPhone", price: 9000m, category: "Mobile", brandName: "Marca Ficticia"), Seller);
        await CreateProduct(api, Electronic("Mando", price: 3000m, category: "Accessory"), Seller);

        Assert.Equal(["iPhone"], Names(await Json(await Shopfront(api, "&category=Mobile"))));
        Assert.Equal(["Laptop barata", "Mando"], Names(await Json(await Shopfront(api, "&category=Laptop,Accessory"))));
        Assert.Equal(["Mando"], Names(await Json(await Shopfront(api, "&minPrice=2000&maxPrice=3000"))));
        Assert.Equal(["Laptop barata"], Names(await Json(await Shopfront(api, "&q=barata"))));
    }

    // --- TIE-10: la marca la escribe quien guarda el electrónico ---

    [Fact]
    public async Task TIE_10_an_electronic_saves_a_typed_brand_trimmed_and_an_empty_one_is_none()
    {
        using var api = Create();

        var withBrand = await CreateProduct(api, Electronic("Con marca", brandName: "  Marca   Ficticia "), Seller);
        var without = await CreateProduct(api, Electronic("Sin marca"), Seller);
        var blank = await CreateProduct(api, Electronic("En blanco", brandName: "   "), Seller);

        Assert.Equal("Marca Ficticia", withBrand.GetProperty("brandName").GetString());
        Assert.Equal(JsonValueKind.Null, withBrand.GetProperty("brandId").ValueKind);
        Assert.Equal(JsonValueKind.Null, without.GetProperty("brandName").ValueKind);
        Assert.Equal(JsonValueKind.Null, blank.GetProperty("brandName").ValueKind);
    }

    [Fact]
    public async Task TIE_10_the_brand_can_be_edited_and_cleared_and_the_change_is_in_the_history()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic(brandName: "Marca Uno"), Seller));

        var edited = await Json(await Send(api, HttpMethod.Put, $"{Panel}/{id}", Electronic(brandName: "Marca Dos"), Seller));
        var cleared = await Json(await Send(api, HttpMethod.Put, $"{Panel}/{id}", Electronic(), Seller));
        var entries = await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Product" && a.EntityId == id.ToString() && a.Action == "Updated.BrandName").ToListAsync());

        Assert.Equal("Marca Dos", edited.GetProperty("brandName").GetString());
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("brandName").ValueKind);
        Assert.Equal(2, entries.Count);
    }

    [Fact]
    public async Task TIE_10_a_brand_of_51_letters_is_rejected_and_50_is_saved()
    {
        using var api = Create();

        var tooLong = await Send(api, HttpMethod.Post, Panel, Electronic(brandName: new string('m', 51)), Seller);
        var limit = await Send(api, HttpMethod.Post, Panel, Electronic(brandName: new string('m', 50)), Seller);

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal("PRODUCTO_INVALIDO", await Code(tooLong));
        Assert.Equal(["brandName"], await Fields(tooLong));
        Assert.Equal(HttpStatusCode.Created, limit.StatusCode);
    }

    [Fact]
    public async Task TIE_10_an_electronic_rejects_a_settings_brand_id_even_if_it_exists()
    {
        using var api = Create();
        var kocom = await BrandId(api, "Kocom");

        var create = await Send(api, HttpMethod.Post, Panel, Electronic(brandId: kocom), Seller);
        var id = IdOf(await CreateProduct(api, Electronic(), Seller));
        var edit = await Send(api, HttpMethod.Put, $"{Panel}/{id}", Electronic(brandId: kocom), Seller);

        foreach (var response in new[] { create, edit })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("PRODUCTO_INVALIDO", await Code(response));
            Assert.Equal(["brandId"], await Fields(response));
        }
    }

    [Fact]
    public async Task TIE_10_intercom_keeps_its_settings_brand_and_rejects_a_typed_one()
    {
        using var api = Create();
        var kocom = await BrandId(api, "Kocom");
        var typed = Body("Videoportero");
        typed["brandName"] = "Marca Ficticia";

        var created = await CreateProduct(api, Body("Videoportero", brandId: kocom));
        var rejected = await Send(api, HttpMethod.Post, Panel, typed);

        Assert.Equal("Kocom", created.GetProperty("brandName").GetString());
        Assert.Equal(kocom, created.GetProperty("brandId").GetGuid());
        Assert.Equal(["brandName"], await Fields(rejected));
        Assert.Equal(["Videoportero"], Names(await Json(await Send(api, HttpMethod.Get, $"/v1/products?brandId={kocom}", role: null))));
    }

    [Fact]
    public async Task TIE_10_the_shop_shows_the_typed_brand_in_the_card_and_the_detail_and_the_search_finds_by_brand()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic("Telefono", category: "Mobile", brandName: "Marca Ficticia"), Seller));
        await CreateProduct(api, Electronic("Consola"), Seller);

        var card = (await Json(await Shopfront(api, "&q=marca"))).EnumerateArray().Single();
        var detail = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));
        var panel = (await Json(await Send(api, HttpMethod.Get, $"{Panel}?area=Electronics", role: Seller))).EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == id);

        Assert.Equal("Telefono", card.GetProperty("name").GetString());
        Assert.Equal("Marca Ficticia", card.GetProperty("brandName").GetString());
        Assert.Equal("Marca Ficticia", detail.GetProperty("brandName").GetString());
        Assert.Equal("Marca Ficticia", panel.GetProperty("brandName").GetString());
        Assert.Equal(["Telefono"], Names(await Json(await Shopfront(api, "&q=FICTICIA"))));
        Assert.Empty(Names(await Json(await Shopfront(api, "&q=inexistente"))));
    }

    [Fact]
    public async Task TIE_10_the_shop_ignores_the_old_brand_id_filter_for_electronics()
    {
        using var api = Create();
        var kocom = await BrandId(api, "Kocom");
        await CreateProduct(api, Electronic("Telefono", brandName: "Kocom"), Seller);

        Assert.Equal(["Telefono"], Names(await Json(await Shopfront(api, $"&brandId={kocom}"))));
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
        Assert.Equal(JsonValueKind.Null, without.GetProperty("warrantyLabel").ValueKind);
        Assert.Equal("Garantía", with.GetProperty("warrantyLabel").GetString());
    }

    private static async Task SetElectronicsWarranty(Api api, int? days, int? usedDays, string? coverage, string? exclusions)
    {
        var set = await Send(api, HttpMethod.Put, "/v1/panel/warranties",
            new { warranties = new[] { new { type = "Electronics", days, usedDays, coverage, exclusions } } });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
    }

    private static async Task<JsonElement> PublicDetail(Api api, Guid id) => await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));

    [Fact]
    public async Task GAR_03_a_used_electronic_with_used_days_shows_them()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic(usage: "Used", condition: "Un rayón"), Seller));
        await SetElectronicsWarranty(api, 30, 15, "fallas de fábrica", "golpes");

        var detail = await PublicDetail(api, id);

        Assert.Equal("15 días de garantía. Cubre fallas de fábrica. No cubre golpes.", detail.GetProperty("warranty").GetString());
        Assert.Equal("Garantía", detail.GetProperty("warrantyLabel").GetString());
    }

    [Fact]
    public async Task GAR_03_a_used_electronic_without_used_days_shows_only_the_conditions()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic(usage: "Used", condition: "Un rayón"), Seller));
        await SetElectronicsWarranty(api, 30, null, "fallas de fábrica", "golpes");

        var detail = await PublicDetail(api, id);

        var text = detail.GetProperty("warranty").GetString()!;
        Assert.Equal("Cubre fallas de fábrica. No cubre golpes.", text);
        Assert.DoesNotContain("30", text);
        Assert.Equal("Condiciones", detail.GetProperty("warrantyLabel").GetString());
    }

    [Fact]
    public async Task GAR_03_a_used_electronic_without_used_days_nor_conditions_has_no_warranty_row()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Electronic(usage: "Used", condition: "Un rayón"), Seller));
        await SetElectronicsWarranty(api, 30, null, null, null);

        var detail = await PublicDetail(api, id);

        Assert.Equal(JsonValueKind.Null, detail.GetProperty("warranty").ValueKind);
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("warrantyLabel").ValueKind);
    }
}
