using System.Net;
using System.Text.Json;
using Flt.IntegrationTests.Orders;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Invoices;

/// <summary>FAC-02 y FAC-08: productos del catálogo en las facturas, sin mezclar tipos, y el inventario que baja una sola vez.</summary>
public class InvoiceProductTests : InvoiceTestBase
{
    private const string Admin = "Administrator";
    private const string Tech = "Technician";
    private const string Products = "/v1/panel/products";

    private static async Task<Guid> NewProduct(OrdersApi api, string name = "Fuente 12V", string? category = "SparePart", decimal price = 450m, int stock = 5,
        bool active = true, string area = "Intercom")
    {
        var response = await Send(api, HttpMethod.Post, Products, new Dictionary<string, object?>
        {
            ["area"] = area, ["name"] = name, ["model"] = "M-1", ["category"] = area == "Intercom" ? category : null, ["price"] = price, ["stock"] = stock,
            ["installMinutes"] = area == "Intercom" ? 30 : 0, ["usage"] = area == "Intercom" ? null : "New", ["isActive"] = active, ["propertyTypes"] = Array.Empty<string>(), ["photoIds"] = Array.Empty<Guid>(),
        }, Admin);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    private static Task<int> StockOf(OrdersApi api, Guid productId) => Query(api, db => db.Products.Where(p => p.Id == productId).Select(p => p.Stock).SingleAsync());

    private static object CatalogLine(Guid productId, int quantity = 1, decimal? unitPrice = null, string? description = null)
        => new { productId, quantity, unitPrice, description };

    private static Dictionary<string, object?> BodyWith(string type, params object[] lines) => InvoiceBody(type, b => b["lines"] = lines);

    private static async Task<string[]> LineFields(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("FACTURA_INVALIDA", body.GetProperty("code").GetString());
        return body.GetProperty("data").GetProperty("fields").EnumerateArray().Select(e => e.GetString()!).ToArray();
    }

    // ---- FAC-02 ----

    [Fact]
    public async Task FAC_02_a_repair_invoice_rejects_a_new_equipment_product()
    {
        using var api = await CreateOrders();
        var equipment = await NewProduct(api, "Videoportero", "VideoIntercom", 6500m);

        var response = await Send(api, HttpMethod.Post, Invoices, BodyWith("Repair", CatalogLine(equipment)), Admin);

        Assert.Contains("lines", await LineFields(response));
    }

    [Fact]
    public async Task FAC_02_a_repair_invoice_takes_a_spare_part_with_the_servers_name_and_price()
    {
        using var api = await CreateOrders();
        var part = await NewProduct(api, "Fuente 12V", "SparePart", 450m);

        var response = await Send(api, HttpMethod.Post, Invoices, BodyWith("Repair", CatalogLine(part, 2, unitPrice: 1m, description: "Otro nombre")), Admin);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = await Json(response);
        var line = invoice.GetProperty("lines")[0];
        Assert.Equal(part, line.GetProperty("productId").GetGuid());
        Assert.Equal("Fuente 12V", line.GetProperty("description").GetString());
        Assert.Equal(450m, line.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(900m, Money(invoice, "subtotal"));
    }

    [Fact]
    public async Task FAC_02_a_new_equipment_invoice_takes_equipment_and_rejects_spare_parts_and_electronics()
    {
        using var api = await CreateOrders();
        var equipment = await NewProduct(api, "Videoportero", "VideoIntercom", 6500m);
        var access = await NewProduct(api, "Lector", "AccessControl", 2000m);
        var part = await NewProduct(api, "Fuente 12V", "SparePart");
        var electronic = await NewProduct(api, "Televisor", null, 9000m, area: "Electronics");

        var ok = await Send(api, HttpMethod.Post, Invoices, BodyWith("NewEquipment", CatalogLine(equipment), CatalogLine(access)), Admin);

        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Contains("lines", await LineFields(await Send(api, HttpMethod.Post, Invoices, BodyWith("NewEquipment", CatalogLine(part)), Admin)));
        Assert.Contains("lines", await LineFields(await Send(api, HttpMethod.Post, Invoices, BodyWith("NewEquipment", CatalogLine(electronic)), Admin)));
    }

    [Fact]
    public async Task FAC_02_an_electronics_invoice_takes_electronics_and_rejects_intercom_products()
    {
        using var api = await CreateOrders();
        var electronic = await NewProduct(api, "Televisor", null, 9000m, area: "Electronics");
        var equipment = await NewProduct(api, "Videoportero", "VideoIntercom", 6500m);

        var ok = await Send(api, HttpMethod.Post, Invoices, BodyWith("Electronics", CatalogLine(electronic), Line("Instalación", 1, 500m)), Admin);

        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Contains("lines", await LineFields(await Send(api, HttpMethod.Post, Invoices, BodyWith("Electronics", CatalogLine(equipment)), Admin)));
    }

    [Fact]
    public async Task FAC_02_a_product_of_another_type_is_also_rejected_when_editing_the_draft()
    {
        using var api = await CreateOrders();
        var equipment = await NewProduct(api, "Videoportero", "VideoIntercom", 6500m);
        var id = await NewDraftId(api, BodyWith("Repair", Line("Mano de obra", 1, 1000m)));
        var update = InvoiceBody("Repair", b => b["lines"] = new[] { CatalogLine(equipment) });
        update.Remove("type");

        var response = await Send(api, HttpMethod.Put, $"{Invoices}/{id}", update, Admin);

        Assert.Contains("lines", await LineFields(response));
        Assert.Equal("Mano de obra", (await Get(api, id)).GetProperty("lines")[0].GetProperty("description").GetString());
    }

    [Fact]
    public async Task FAC_02_a_draft_accepts_a_catalog_line_when_editing()
    {
        using var api = await CreateOrders();
        var part = await NewProduct(api);
        var id = await NewDraftId(api, BodyWith("Repair", Line("Mano de obra", 1, 1000m)));
        var update = InvoiceBody("Repair", b => b["lines"] = new[] { Line("Mano de obra", 1, 1000m), CatalogLine(part, 2) });
        update.Remove("type");

        var response = await Send(api, HttpMethod.Put, $"{Invoices}/{id}", update, Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1900m, Money(await Json(response), "subtotal"));
    }

    [Fact]
    public async Task FAC_02_an_inactive_or_unknown_product_is_rejected()
    {
        using var api = await CreateOrders();
        var inactive = await NewProduct(api, active: false);

        Assert.Contains("lines", await LineFields(await Send(api, HttpMethod.Post, Invoices, BodyWith("Repair", CatalogLine(inactive)), Admin)));
        Assert.Contains("lines", await LineFields(await Send(api, HttpMethod.Post, Invoices, BodyWith("Repair", CatalogLine(Guid.NewGuid())), Admin)));
    }

    [Fact]
    public async Task FAC_02_a_catalog_line_needs_a_valid_quantity()
    {
        using var api = await CreateOrders();
        var part = await NewProduct(api);

        Assert.Contains("lines", await LineFields(await Send(api, HttpMethod.Post, Invoices, BodyWith("Repair", CatalogLine(part, 0)), Admin)));
    }

    [Fact]
    public async Task FAC_02_a_blank_line_does_not_change_the_inventory()
    {
        using var api = await CreateOrders();
        var electronic = await NewProduct(api, "Televisor", null, 9000m, 3, area: "Electronics");
        var id = await NewDraftId(api, BodyWith("Electronics", Line("Cable HDMI", 2, 500m)), role: Admin);

        await Issue(api, id, Admin);

        Assert.Equal(3, await StockOf(api, electronic));
        Assert.False(await Query(api, db => db.Invoices.Where(i => i.Id == id).Select(i => i.InventoryDeducted).SingleAsync()));
    }

    [Fact]
    public async Task FAC_02_adding_a_product_to_a_draft_takes_name_and_price_from_the_catalog()
    {
        using var api = await CreateOrders();
        var part = await NewProduct(api, "Fuente 12V", "SparePart", 450m);
        var id = await NewDraftId(api, BodyWith("Repair", Line("Mano de obra", 1, 1000m)), role: Admin);

        var response = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/products", new { productId = part, quantity = 3 }, Admin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invoice = await Json(response);
        Assert.Equal(2, invoice.GetProperty("lines").GetArrayLength());
        Assert.Equal(2350m, Money(invoice, "subtotal"));
        Assert.Contains("lines", await LineFields(await Send(api, HttpMethod.Post, $"{Invoices}/{id}/products", new { productId = Guid.NewGuid(), quantity = 1 }, Admin)));
    }

    // ---- FAC-08 ----

    [Fact]
    public async Task FAC_08_a_blank_invoice_deducts_the_inventory_when_it_is_issued_and_a_draft_does_not()
    {
        using var api = await CreateOrders();
        var electronic = await NewProduct(api, "Televisor", null, 9000m, 5, area: "Electronics");
        var id = await NewDraftId(api, BodyWith("Electronics", CatalogLine(electronic, 2), CatalogLine(electronic, 1)), role: Admin);
        Assert.Equal(5, await StockOf(api, electronic));

        await Issue(api, id, Admin);

        Assert.Equal(2, await StockOf(api, electronic));
        Assert.True(await Query(api, db => db.Invoices.Where(i => i.Id == id).Select(i => i.InventoryDeducted).SingleAsync()));
    }

    [Fact]
    public async Task FAC_08_an_invoice_made_from_an_order_does_not_deduct_again()
    {
        using var api = await CreateOrders();
        var part = await NewProduct(api, stock: 4);
        var orderId = await RepairOrder(api, visitPaid: false);
        var body = new Dictionary<string, object?> { ["orderId"] = orderId, ["lines"] = new[] { CatalogLine(part, 2) } };

        var draft = await NewDraft(api, body);
        var id = draft.GetProperty("id").GetGuid();
        await Issue(api, id, Admin);

        Assert.Equal(4, await StockOf(api, part));
        Assert.False(await Query(api, db => db.Invoices.Where(i => i.Id == id).Select(i => i.InventoryDeducted).SingleAsync()));
    }

    [Fact]
    public async Task FAC_08_not_enough_stock_returns_409_and_changes_nothing()
    {
        using var api = await CreateOrders();
        var plenty = await NewProduct(api, "Televisor", null, 9000m, 10, area: "Electronics");
        var scarce = await NewProduct(api, "Monitor", null, 5000m, 1, area: "Electronics");
        var id = await NewDraftId(api, BodyWith("Electronics", CatalogLine(plenty, 2), CatalogLine(scarce, 2)), role: Admin);

        var response = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/issue", role: Admin);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await Json(response);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", error.GetProperty("code").GetString());
        Assert.Contains("Monitor", error.GetProperty("message").GetString());
        Assert.Equal(10, await StockOf(api, plenty));
        Assert.Equal(1, await StockOf(api, scarce));
        var invoice = await Get(api, id, Admin);
        Assert.Equal("Draft", invoice.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, invoice.GetProperty("number").ValueKind);
    }

    [Fact]
    public async Task FAC_08_voiding_an_issued_invoice_returns_the_inventory_once()
    {
        using var api = await CreateOrders();
        var electronic = await NewProduct(api, "Televisor", null, 9000m, 5, area: "Electronics");
        var id = await NewDraftId(api, BodyWith("Electronics", CatalogLine(electronic, 3)), role: Admin);
        await Issue(api, id, Admin);
        Assert.Equal(2, await StockOf(api, electronic));

        var first = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/void", new { reason = "Error de captura" }, Admin);
        var second = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/void", new { reason = "Otra vez" }, Admin);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(5, await StockOf(api, electronic));
    }

    [Fact]
    public async Task FAC_08_voiding_a_draft_or_an_invoice_from_an_order_does_not_touch_the_inventory()
    {
        using var api = await CreateOrders();
        var electronic = await NewProduct(api, "Televisor", null, 9000m, 5, area: "Electronics");
        var part = await NewProduct(api, stock: 4);
        var draft = await NewDraftId(api, BodyWith("Electronics", CatalogLine(electronic, 3)), role: Admin);
        var orderId = await RepairOrder(api, visitPaid: false);
        var fromOrder = (await NewDraft(api, new Dictionary<string, object?> { ["orderId"] = orderId, ["lines"] = new[] { CatalogLine(part, 2) } })).GetProperty("id").GetGuid();
        await Issue(api, fromOrder, Admin);

        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Post, $"{Invoices}/{draft}/void", new { reason = "No va" }, Admin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Post, $"{Invoices}/{fromOrder}/void", new { reason = "No va" }, Admin)).StatusCode);

        Assert.Equal(5, await StockOf(api, electronic));
        Assert.Equal(4, await StockOf(api, part));
    }

    // ---- Permisos por tipo ----

    [Fact]
    public async Task The_salesperson_only_uses_electronics_invoices()
    {
        using var api = await CreateOrders();
        var own = await NewDraftId(api, InvoiceBody("Electronics"), role: Admin);
        var repair = await NewDraftId(api, InvoiceBody("Repair"), role: Admin);
        const string seller = "Salesperson";

        Assert.Equal(HttpStatusCode.Created, (await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Electronics"), seller)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Get, $"{Invoices}/{own}", role: seller)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Post, $"{Invoices}/{own}/issue", role: seller)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Pay(api, own, 100m)).StatusCode);

        foreach (var type in new[] { "Repair", "NewEquipment" })
        {
            var response = await Send(api, HttpMethod.Post, Invoices, InvoiceBody(type), seller);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("ACCESO_DENEGADO", await Code(response));
        }

        foreach (var (method, path) in new[]
        {
            (HttpMethod.Get, $"{Invoices}/{repair}"), (HttpMethod.Put, $"{Invoices}/{repair}"), (HttpMethod.Post, $"{Invoices}/{repair}/issue"),
            (HttpMethod.Post, $"{Invoices}/{repair}/payments"), (HttpMethod.Post, $"{Invoices}/{repair}/void"), (HttpMethod.Post, $"{Invoices}/{repair}/send"),
            (HttpMethod.Get, $"{Invoices}/{repair}/pdf"), (HttpMethod.Post, $"{Invoices}/{repair}/products"),
        })
        {
            var response = await Send(api, method, path, method == HttpMethod.Get ? null : new { reason = "x", amount = 1, productId = Guid.NewGuid(), quantity = 1 }, seller);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("ACCESO_DENEGADO", await Code(response));
        }
    }

    [Fact]
    public async Task The_technician_uses_repair_and_new_equipment_but_not_electronics()
    {
        using var api = await CreateOrders();
        var electronics = await NewDraftId(api, InvoiceBody("Electronics"), role: Admin);

        Assert.Equal(HttpStatusCode.Created, (await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Repair"), Tech)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(api, HttpMethod.Post, Invoices, InvoiceBody("NewEquipment"), Tech)).StatusCode);
        var denied = await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Electronics"), Tech);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("ACCESO_DENEGADO", await Code(denied));
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(api, HttpMethod.Get, $"{Invoices}/{electronics}", role: Tech)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(api, HttpMethod.Post, $"{Invoices}/{electronics}/issue", role: Tech)).StatusCode);
    }

    [Fact]
    public async Task The_list_and_its_summary_only_bring_the_types_the_role_can_see()
    {
        using var api = await CreateOrders();
        await NewDraftId(api, InvoiceBody("Electronics"), role: Admin);
        await NewDraftId(api, InvoiceBody("Repair"), role: Admin);
        var issued = await NewDraftId(api, InvoiceBody("NewEquipment"), role: Admin);
        await Issue(api, issued, Admin);

        async Task<string[]> Types(string role)
        {
            var response = await Send(api, HttpMethod.Get, Invoices, role: role);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await Json(response)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("type").GetString()!).Order().ToArray();
        }

        Assert.Equal(["Electronics", "NewEquipment", "Repair"], await Types(Admin));
        Assert.Equal(["Electronics"], await Types("Salesperson"));
        Assert.Equal(["NewEquipment", "Repair"], await Types(Tech));
        var summary = (await Json(await Send(api, HttpMethod.Get, Invoices, role: "Salesperson"))).GetProperty("summary");
        Assert.Equal(0m, summary.GetProperty("billed").GetDecimal());
    }

    // ---- Catálogo público ----

    [Fact]
    public async Task A_spare_part_is_managed_in_the_panel_but_the_public_catalog_never_shows_it()
    {
        using var api = await CreateOrders();
        var part = await NewProduct(api, "Fuente 12V", "SparePart");
        var equipment = await NewProduct(api, "Videoportero", "VideoIntercom", 6500m);

        var list = await Json(await api.Client.GetAsync("/v1/products"));
        var detail = await api.Client.GetAsync($"/v1/products/{part}");
        var byCategory = await Json(await api.Client.GetAsync("/v1/products?category=SparePart"));
        var panel = await Json(await Send(api, HttpMethod.Get, $"{Products}?area=Intercom", role: Admin));

        Assert.Equal(["Videoportero"], list.EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToArray());
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        Assert.Empty(byCategory.EnumerateArray());
        Assert.Equal(2, panel.GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await api.Client.GetAsync($"/v1/products/{equipment}")).StatusCode);
    }
}
