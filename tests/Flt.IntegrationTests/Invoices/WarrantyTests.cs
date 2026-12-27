using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Invoices;

/// <summary>GAR-01 y GAR-02. Hoy es martes 10 de marzo de 2026.</summary>
public class WarrantyTests : InvoiceTestBase
{
    private const string Warranties = "/v1/panel/warranties";

    private static Task<HttpResponseMessage> Configure(OrdersApi api, string type, int? days, int? usedDays = null, string? coverage = null, string? exclusions = null)
        => Send(api, HttpMethod.Put, Warranties, new { warranties = new[] { new { type, days, usedDays, coverage, exclusions } } });

    private static async Task ConfigureOk(OrdersApi api, string type, int days, int? usedDays = null, string? coverage = null, string? exclusions = null)
        => Assert.Equal(HttpStatusCode.OK, (await Configure(api, type, days, usedDays, coverage, exclusions)).StatusCode);

    private static JsonElement WarrantyOf(JsonElement invoice) => invoice.GetProperty("warranty");

    [Fact]
    public async Task The_three_warranties_start_empty_and_nothing_is_invented()
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Get, Warranties);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await Json(response)).EnumerateArray().ToArray();
        Assert.Equal(new[] { "Repair", "NewEquipment", "Electronics" }, items.Select(i => i.GetProperty("type").GetString()));
        Assert.All(items, i =>
        {
            Assert.False(i.GetProperty("isConfigured").GetBoolean());
            Assert.Equal(JsonValueKind.Null, i.GetProperty("days").ValueKind);
        });
    }

    [Fact]
    public async Task The_salesperson_reads_the_warranties_to_invoice_electronics_but_cannot_edit_them()
    {
        using var api = await CreateOrders();

        var read = await Send(api, HttpMethod.Get, Warranties, null, "Salesperson");
        var edit = await Send(api, HttpMethod.Put, Warranties, new { warranties = Array.Empty<object>() }, "Salesperson");

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
    }

    [Fact]
    public async Task Warranties_are_edited_by_the_area_users_and_validated()
    {
        using var api = await CreateOrders();

        var forbidden = await Send(api, HttpMethod.Put, Warranties, new { warranties = Array.Empty<object>() }, "Salesperson");
        var negative = await Configure(api, "Repair", -1);
        var unknown = await Configure(api, "Other", 10);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal("GARANTIA_INVALIDA", await Code(negative));
        Assert.Contains("days", await Fields(negative));
        Assert.Contains("type", await Fields(unknown));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.GetAsync(Warranties)).StatusCode);
    }

    [Fact]
    public async Task Changing_a_warranty_leaves_one_line_per_field_in_the_history()
    {
        using var api = await CreateOrders();
        await ConfigureOk(api, "Repair", 90, null, "la mano de obra", null);
        await ConfigureOk(api, "Repair", 90, null, "la mano de obra", null);

        var actions = await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Warranty").Select(a => a.Action).ToListAsync());

        Assert.Equal(new[] { "Updated.Coverage", "Updated.Days" }, actions.Order());
    }

    [Theory]
    [InlineData("Repair")]
    [InlineData("NewEquipment")]
    public async Task GAR_01_the_warranty_of_the_type_is_proposed_with_or_without_an_order(string type)
    {
        using var api = await CreateOrders();
        await ConfigureOk(api, type, 90, null, "los repuestos cambiados", "daños por agua");

        var invoice = await NewDraft(api, InvoiceBody(type));

        var warranty = WarrantyOf(invoice);
        Assert.Null(invoice.GetProperty("orderId").GetString());
        Assert.True(warranty.GetProperty("isConfigured").GetBoolean());
        Assert.True(warranty.GetProperty("included").GetBoolean());
        Assert.Contains("Cubre los repuestos cambiados.", warranty.GetProperty("text").GetString());
    }

    [Fact]
    public async Task GAR_01_an_invoice_from_an_order_proposes_the_repair_warranty()
    {
        using var api = await CreateOrders();
        await ConfigureOk(api, "Repair", 60);
        var orderId = await RepairOrder(api, visitPaid: false);

        var invoice = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });

        Assert.True(WarrantyOf(invoice).GetProperty("included").GetBoolean());
    }

    [Fact]
    public async Task GAR_01_without_a_configured_warranty_none_is_proposed_and_asking_for_one_is_rejected()
    {
        using var api = await CreateOrders();

        var invoice = await NewDraft(api, InvoiceBody("Repair"));
        var asking = await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Repair", b => b["includeWarranty"] = true));

        Assert.False(WarrantyOf(invoice).GetProperty("isConfigured").GetBoolean());
        Assert.False(WarrantyOf(invoice).GetProperty("included").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, asking.StatusCode);
        Assert.Contains("includeWarranty", await Fields(asking));
    }

    [Fact]
    public async Task GAR_01_the_user_can_remove_the_warranty_and_the_invoice_says_it_is_sold_without_one()
    {
        using var api = await CreateOrders();
        await ConfigureOk(api, "Electronics", 30, 7);
        var id = await NewDraftId(api, InvoiceBody("Electronics"));

        var removed = await Json(await Send(api, HttpMethod.Put, $"{Invoices}/{id}", new
        {
            customerName = "Marta Ruiz", customerEmail = "marta@correo.com", customerPhone = "8295550101", lines = new[] { Line() }, includeWarranty = false,
        }));
        var issued = await Issue(api, id);

        Assert.False(WarrantyOf(removed).GetProperty("included").GetBoolean());
        Assert.False(WarrantyOf(issued).GetProperty("included").GetBoolean());
        Assert.Equal("Se vende sin garantía.", WarrantyOf(issued).GetProperty("text").GetString());
    }

    [Fact]
    public async Task GAR_02_the_electronics_warranty_text_includes_the_policy_for_new_and_for_used()
    {
        using var api = await CreateOrders();
        await ConfigureOk(api, "Electronics", 30, 7);

        var issued = await Issue(api, await NewDraftId(api, InvoiceBody("Electronics")));

        var text = WarrantyOf(issued).GetProperty("text").GetString()!;
        Assert.Contains("nuevos: 30 días", text);
        Assert.Contains("usados: 7 días", text);
        Assert.Equal("Garantía de electrónicos", WarrantyOf(issued).GetProperty("title").GetString());
    }

    [Fact]
    public async Task GAR_02_editing_the_warranty_in_settings_does_not_change_issued_invoices()
    {
        using var api = await CreateOrders();
        await ConfigureOk(api, "Repair", 90, null, "la mano de obra", "golpes");
        var id = await NewDraftId(api, InvoiceBody("Repair"));
        var before = WarrantyOf(await Issue(api, id)).GetProperty("text").GetString();
        Assert.Contains("8 de junio de 2026", before);

        await ConfigureOk(api, "Repair", 30, null, "otra cosa", "nada");
        var after = WarrantyOf(await Get(api, id)).GetProperty("text").GetString();

        Assert.Equal(before, after);
        var later = WarrantyOf(await Issue(api, await NewDraftId(api, InvoiceBody("Repair")))).GetProperty("text").GetString();
        Assert.Contains("9 de abril de 2026", later);
    }
}
