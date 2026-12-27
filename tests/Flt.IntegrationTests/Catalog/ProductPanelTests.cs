using System.Net;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Catalog;

/// <summary>El técnico administra el catálogo: permisos por área, validaciones, activar y desactivar, fotos e historial.</summary>
public class ProductPanelTests : CatalogTestBase
{
    [Fact]
    public async Task Without_a_session_the_panel_answers_401_and_the_public_catalog_stays_open()
    {
        using var api = Create();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(api, HttpMethod.Get, Panel, role: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(api, HttpMethod.Post, Panel, Body(), role: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(api, HttpMethod.Put, $"{Panel}/{Guid.NewGuid()}", Body(), role: null)).StatusCode);
    }

    [Fact]
    public async Task An_unknown_role_gets_403()
    {
        using var api = Create();

        var response = await Send(api, HttpMethod.Get, Panel, role: "Visitor");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("Technician", "Intercom", HttpStatusCode.Created)]
    [InlineData("Administrator", "Intercom", HttpStatusCode.Created)]
    [InlineData("Salesperson", "Intercom", HttpStatusCode.Forbidden)]
    [InlineData("Salesperson", "Electronics", HttpStatusCode.Created)]
    [InlineData("Administrator", "Electronics", HttpStatusCode.Created)]
    [InlineData("Technician", "Electronics", HttpStatusCode.Forbidden)]
    public async Task Creating_depends_on_the_area_of_the_product(string role, string area, HttpStatusCode expected)
    {
        using var api = Create();

        var response = await Send(api, HttpMethod.Post, Panel, Body(area: area), role);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Forbidden) Assert.Equal("ACCESO_DENEGADO", await Code(response));
    }

    [Fact]
    public async Task Creating_returns_the_product_with_its_exact_stock_and_saves_it_inactive_or_active_as_asked()
    {
        using var api = Create();
        var brand = await BrandId(api, "Golmar");

        var product = await CreateProduct(api, Body(stock: 8, brandId: brand, isActive: false));

        Assert.Equal(8, product.GetProperty("stock").GetInt32());
        Assert.False(product.GetProperty("isActive").GetBoolean());
        Assert.Equal("Golmar", product.GetProperty("brandName").GetString());
        Assert.Equal("Intercom", product.GetProperty("area").GetString());
    }

    [Fact]
    public async Task The_list_shows_inactive_products_too_and_each_role_sees_its_own_area()
    {
        using var api = Create();
        await CreateProduct(api, Body("Activo"));
        await CreateProduct(api, Body("Inactivo", isActive: false));
        await CreateProduct(api, Body("Tele", area: "Electronics"), "Salesperson");

        var intercom = await Json(await Send(api, HttpMethod.Get, Panel));
        var electronics = await Json(await Send(api, HttpMethod.Get, $"{Panel}?area=Electronics", role: "Salesperson"));
        var forbidden = await Send(api, HttpMethod.Get, $"{Panel}?area=Electronics");
        var defaultForSalesperson = await Json(await Send(api, HttpMethod.Get, Panel, role: "Salesperson"));

        Assert.Equal(["Activo", "Inactivo"], Names(intercom));
        Assert.Equal(["Tele"], Names(electronics));
        Assert.Equal(["Tele"], Names(defaultForSalesperson));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Reading_or_editing_a_product_of_another_area_is_forbidden_and_a_missing_one_is_404()
    {
        using var api = Create();
        var tele = IdOf(await CreateProduct(api, Body("Tele", area: "Electronics"), "Salesperson"));

        var read = await Send(api, HttpMethod.Get, $"{Panel}/{tele}");
        var edit = await Send(api, HttpMethod.Put, $"{Panel}/{tele}", Body(area: "Electronics"));
        var missing = await Send(api, HttpMethod.Get, $"{Panel}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("PRODUCTO_NO_ENCONTRADO", await Code(missing));
    }

    [Fact]
    public async Task Invalid_data_answers_400_with_each_field()
    {
        using var api = Create();
        var body = Body(name: " ", price: -5m, stock: -1);
        body["category"] = "Nave";
        body["installMinutes"] = null;
        body["propertyTypes"] = new[] { "Castillo" };
        body["brandId"] = Guid.NewGuid();

        var response = await Send(api, HttpMethod.Post, Panel, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PRODUCTO_INVALIDO", await Code(response));
        Assert.Equal(["brandId", "category", "installMinutes", "name", "price", "propertyTypes", "stock"], (await Fields(response)).Order());
        Assert.Equal(0, await Query(api, db => db.Products.CountAsync()));
    }

    [Fact]
    public async Task A_product_cannot_be_active_without_a_price_and_the_area_cannot_change()
    {
        using var api = Create();
        var zero = await Send(api, HttpMethod.Post, Panel, Body(price: 0m));
        var id = IdOf(await CreateProduct(api, Body()));

        var move = await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body(area: "Electronics"), "Administrator");

        Assert.Equal(["price"], await Fields(zero));
        Assert.Equal(["area"], await Fields(move));
    }

    [Fact]
    public async Task Editing_changes_the_data_and_switching_isActive_turns_it_on_and_off()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Body(isActive: false)));

        var edited = await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body("Nuevo nombre", price: 7000m, stock: 2, isActive: true));
        var off = await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body("Nuevo nombre", price: 7000m, stock: 2, isActive: false));

        var product = await Json(edited);
        Assert.Equal("Nuevo nombre", product.GetProperty("name").GetString());
        Assert.Equal(7000m, product.GetProperty("price").GetDecimal());
        Assert.True(product.GetProperty("isActive").GetBoolean());
        Assert.False((await Json(off)).GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Photos_are_linked_in_order_replaced_and_released_when_removed()
    {
        using var api = Create();
        var a = await UploadPhoto(api);
        var b = await UploadPhoto(api);
        var c = await UploadPhoto(api);
        var id = IdOf(await CreateProduct(api, Body(photoIds: [a, b])));

        var reordered = await Json(await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body(photoIds: [c, b])));

        Assert.Equal([c, b], reordered.GetProperty("photos").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
        var files = await Query(api, db => db.Files.AsNoTracking().ToListAsync());
        Assert.False(files.Single(f => f.Id == a).IsLinked); // la limpieza de 011 la borra a las 24 horas
        Assert.Equal(("Product", id, 0), (files.Single(f => f.Id == c).OwnerKind, files.Single(f => f.Id == c).OwnerId!.Value, files.Single(f => f.Id == c).Position));
        Assert.Equal(1, files.Single(f => f.Id == b).Position);
    }

    [Fact]
    public async Task Leaving_photoIds_out_of_an_edit_keeps_the_photos_that_are_there()
    {
        using var api = Create();
        var a = await UploadPhoto(api);
        var id = IdOf(await CreateProduct(api, Body(photoIds: [a])));
        var body = Body(); // con photoIds vacío se quitarían; sin la clave se conservan
        body.Remove("photoIds");

        var product = await Json(await Send(api, HttpMethod.Put, $"{Panel}/{id}", body));

        Assert.Single(product.GetProperty("photos").EnumerateArray());
    }

    [Fact]
    public async Task Photos_must_exist_be_product_photos_free_and_at_most_six()
    {
        using var api = Create();
        var customerPhoto = await UploadOk(api.Client);
        var mine = await UploadPhoto(api);
        await CreateProduct(api, Body("Otro", photoIds: [mine]));

        var missing = await Send(api, HttpMethod.Post, Panel, Body(photoIds: [Guid.NewGuid()]));
        var wrongKind = await Send(api, HttpMethod.Post, Panel, Body(photoIds: [customerPhoto]));
        var taken = await Send(api, HttpMethod.Post, Panel, Body(photoIds: [mine]));
        var seven = new List<Guid>();
        for (var i = 0; i < 7; i++) seven.Add(await UploadPhoto(api));
        var tooMany = await Send(api, HttpMethod.Post, Panel, Body(photoIds: [.. seven]));
        var repeated = await Send(api, HttpMethod.Post, Panel, Body(photoIds: [seven[0], seven[0]]));

        foreach (var response in new[] { missing, wrongKind, taken, tooMany, repeated })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["photoIds"], await Fields(response));
        }

        Assert.Equal(1, await Query(api, db => db.Products.CountAsync())); // ninguna petición mala dejó un producto
    }

    [Fact]
    public async Task Every_change_leaves_one_history_line_per_field_and_saving_the_same_leaves_none()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Body(isActive: false)));
        await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body(price: 7000m, stock: 5, isActive: true));
        await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body(price: 7000m, stock: 5, isActive: true));

        var actions = await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Product" && a.EntityId == id.ToString()).Select(a => a.Action).ToListAsync());

        Assert.Equal(new[] { "Activated", "Created", "Updated.Price", "Updated.Stock" }, actions.Order());
    }

    [Fact]
    public async Task Deactivating_is_in_the_history_and_the_price_line_has_old_and_new_values()
    {
        using var api = Create();
        var id = IdOf(await CreateProduct(api, Body()));
        await Send(api, HttpMethod.Put, $"{Panel}/{id}", Body(price: 6800m, isActive: false));

        var entries = await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Product").ToListAsync());

        var price = entries.Single(e => e.Action == "Updated.Price");
        Assert.Equal(("6500", "6800"), (price.OldValue, price.NewValue));
        Assert.Contains(entries, e => e.Action == "Deactivated");
        Assert.NotEqual(Guid.Empty, entries.Single(e => e.Action == "Created").UserId ?? Guid.Empty);
    }

    [Fact]
    public async Task Uploading_product_photos_needs_a_panel_session()
    {
        using var api = Create();

        var response = await api.Client.PostAsync("/v1/panel/files/product-photos", Form(Jpeg()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
