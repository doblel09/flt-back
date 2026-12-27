using System.Net;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Catalog;

/// <summary>EQU-01 y EQU-08: lo que ve el cliente, sin sesión.</summary>
public class CatalogTests : CatalogTestBase
{
    [Fact]
    public async Task EQU_01_the_catalog_starts_empty_and_needs_no_session()
    {
        using var api = Create();

        var response = await Send(api, HttpMethod.Get, "/v1/products", role: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await Json(response)).EnumerateArray());
    }

    [Fact]
    public async Task EQU_01_an_inactive_product_does_not_appear()
    {
        using var api = Create();
        await CreateProduct(api, Body("Activo"));
        await CreateProduct(api, Body("Inactivo", isActive: false));

        var list = await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null));

        Assert.Equal(["Activo"], Names(list));
    }

    [Fact]
    public async Task EQU_01_only_the_intercom_area_is_listed()
    {
        using var api = Create();
        await CreateProduct(api, Body("Intercom"));
        await CreateProduct(api, Body("Televisor", area: "Electronics", brandId: null), "Salesperson");

        var list = await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null));

        Assert.Equal(["Intercom"], Names(list));
    }

    [Fact]
    public async Task EQU_01_every_card_says_installation_is_included_and_never_shows_the_exact_stock()
    {
        using var api = Create();
        await CreateProduct(api, Body(stock: 8));

        var card = (await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null))).EnumerateArray().Single();

        Assert.True(card.GetProperty("installationIncluded").GetBoolean());
        Assert.True(card.GetProperty("available").GetBoolean());
        Assert.False(card.TryGetProperty("stock", out _));
        Assert.Equal("Videoporteros", card.GetProperty("categoryName").GetString());
        Assert.Equal(6500m, card.GetProperty("price").GetDecimal());
    }

    [Fact]
    public async Task EQU_01_a_sold_out_product_stays_visible_as_not_available()
    {
        using var api = Create();
        await CreateProduct(api, Body("Agotado", stock: 0));

        var card = (await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null))).EnumerateArray().Single();

        Assert.False(card.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task EQU_01_filters_by_category()
    {
        using var api = Create();
        await CreateProduct(api, Body("Video", "VideoIntercom"));
        await CreateProduct(api, Body("Audio", "AudioIntercom"));

        var list = await Json(await Send(api, HttpMethod.Get, "/v1/products?category=AudioIntercom", role: null));

        Assert.Equal(["Audio"], Names(list));
    }

    [Fact]
    public async Task EQU_01_filters_by_brand()
    {
        using var api = Create();
        var kocom = await BrandId(api, "Kocom");
        await CreateProduct(api, Body("De Kocom", brandId: kocom));
        await CreateProduct(api, Body("Sin marca"));

        var list = await Json(await Send(api, HttpMethod.Get, $"/v1/products?brandId={kocom}", role: null));

        Assert.Equal(["De Kocom"], Names(list));
        Assert.Equal("Kocom", list.EnumerateArray().Single().GetProperty("brandName").GetString());
    }

    [Fact]
    public async Task EQU_01_filters_by_price_range_with_both_ends_included()
    {
        using var api = Create();
        await CreateProduct(api, Body("Barato", price: 1000m));
        await CreateProduct(api, Body("Medio", price: 5000m));
        await CreateProduct(api, Body("Caro", price: 9000m));

        var middle = await Json(await Send(api, HttpMethod.Get, "/v1/products?minPrice=1000&maxPrice=5000", role: null));
        var from = await Json(await Send(api, HttpMethod.Get, "/v1/products?minPrice=5001", role: null));

        Assert.Equal(["Barato", "Medio"], Names(middle));
        Assert.Equal(["Caro"], Names(from));
    }

    [Fact]
    public async Task EQU_01_filters_by_property_type_and_a_product_without_types_fits_any()
    {
        using var api = Create();
        await CreateProduct(api, Body("Casa", propertyTypes: ["House"]));
        await CreateProduct(api, Body("Edificio", propertyTypes: ["Building"]));
        await CreateProduct(api, Body("Cualquiera", propertyTypes: []));

        var building = await Json(await Send(api, HttpMethod.Get, "/v1/products?propertyType=Building", role: null));

        Assert.Equal(["Cualquiera", "Edificio"], Names(building));
    }

    [Fact]
    public async Task EQU_01_an_unknown_filter_value_is_a_bad_request()
    {
        using var api = Create();

        var response = await Send(api, HttpMethod.Get, "/v1/products?category=Nave&propertyType=Castillo", role: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
        Assert.Equal(["category", "propertyType"], await Fields(response));
    }

    [Fact]
    public async Task EQU_01_the_card_has_the_first_photo_as_a_temporary_link()
    {
        using var api = Create();
        var first = await UploadPhoto(api);
        var second = await UploadPhoto(api);
        await CreateProduct(api, Body(photoIds: [second, first]));

        var card = (await Json(await Send(api, HttpMethod.Get, "/v1/products", role: null))).EnumerateArray().Single();

        Assert.Contains("product-photos/", card.GetProperty("imageUrl").GetString());
        Assert.Contains($"{second:N}", card.GetProperty("imageUrl").GetString());
        Assert.Contains("X-Expires=600", card.GetProperty("imageUrl").GetString());
    }

    [Fact]
    public async Task EQU_08_the_detail_has_several_images_in_order_price_and_installation()
    {
        using var api = Create();
        var photos = new[] { await UploadPhoto(api), await UploadPhoto(api), await UploadPhoto(api) };
        var created = await CreateProduct(api, Body(photoIds: photos));

        var response = await Send(api, HttpMethod.Get, $"/v1/products/{IdOf(created)}", role: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        Assert.Equal(photos, detail.GetProperty("images").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
        Assert.All(detail.GetProperty("images").EnumerateArray(), i => Assert.StartsWith("https://", i.GetProperty("url").GetString()));
        Assert.Equal(6500m, detail.GetProperty("price").GetDecimal());
        Assert.True(detail.GetProperty("installationIncluded").GetBoolean());
        Assert.Equal(60, detail.GetProperty("installMinutes").GetInt32());
        Assert.Equal("Pantalla y estación exterior", detail.GetProperty("includes").GetString());
    }

    [Fact]
    public async Task EQU_08_the_detail_shows_the_new_equipment_warranty_only_when_it_is_configured()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Body()));

        var without = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));
        await ConfigureNewEquipmentWarranty(api, 365);
        var with = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));

        Assert.Equal(System.Text.Json.JsonValueKind.Null, without.GetProperty("warranty").ValueKind);
        Assert.Equal("365 días de garantía. Cubre defectos de fábrica.", with.GetProperty("warranty").GetString());
        Assert.Equal("Garantía", with.GetProperty("warrantyLabel").GetString()); // GAR-03: sin cambio para intercomunicación
    }

    [Fact]
    public async Task EQU_08_the_detail_says_available_or_not_without_the_exact_number()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Body(stock: 3)));

        var detail = await Json(await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null));

        Assert.True(detail.GetProperty("available").GetBoolean());
        Assert.False(detail.TryGetProperty("stock", out _));
    }

    [Fact]
    public async Task EQU_08_an_inactive_or_unknown_product_is_not_found_the_same_way()
    {
        using var api = Create();
        var inactive = IdOf(await CreateProduct(api, Body(isActive: false)));
        var inactiveElectronic = IdOf(await CreateProduct(api, Body("Tele", area: "Electronics", isActive: false), "Salesperson"));

        var responses = new[] { inactive, inactiveElectronic, Guid.NewGuid() }.Select(id => Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null)).ToArray();

        foreach (var task in responses)
        {
            var response = await task;
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("PRODUCTO_NO_ENCONTRADO", await Code(response));
        }
    }

    [Fact]
    public async Task EQU_08_a_product_switched_off_disappears_from_the_detail()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Body()));
        await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body(isActive: false));

        Assert.Equal(HttpStatusCode.NotFound, (await Send(api, HttpMethod.Get, $"/v1/products/{id}", role: null)).StatusCode);
        Assert.Equal(1, await Query(api, db => db.Products.CountAsync())); // desactivar nunca borra
    }
}
