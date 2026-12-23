using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Invoices;

/// <summary>FAC-01 a FAC-07. Hoy es martes 10 de marzo de 2026.</summary>
public class InvoiceTests : InvoiceTestBase
{
    // ---- FAC-01 ----

    [Fact]
    public async Task FAC_01_a_blank_invoice_is_saved_as_a_draft_without_number()
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Electronics"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = await Json(response);
        Assert.Equal("Draft", invoice.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, invoice.GetProperty("number").ValueKind);
        Assert.Equal("Electronics", invoice.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, invoice.GetProperty("orderId").ValueKind);
        Assert.Equal("Marta Ruiz", invoice.GetProperty("customerName").GetString());
        Assert.Equal(1000m, Money(invoice, "total"));
        Assert.Equal(1000m, Money(invoice, "balance"));
    }

    [Fact]
    public async Task FAC_01_an_invoice_can_come_from_an_order_and_takes_its_customer()
    {
        using var api = await CreateOrders();
        var orderId = await RepairOrder(api, visitPaid: false);

        var invoice = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });

        Assert.Equal("Repair", invoice.GetProperty("type").GetString());
        Assert.Equal(orderId, invoice.GetProperty("orderId").GetGuid());
        Assert.Equal("0001", invoice.GetProperty("orderNumber").GetString());
        Assert.Equal("Ana Pérez", invoice.GetProperty("customerName").GetString());
        Assert.Equal("ana@correo.com", invoice.GetProperty("customerEmail").GetString());
    }

    [Fact]
    public async Task FAC_01_the_invoice_has_a_single_known_type()
    {
        using var api = await CreateOrders();
        var orderId = await RepairOrder(api, visitPaid: false);

        foreach (var type in new string?[] { null, "Other", "" })
        {
            var response = await Send(api, HttpMethod.Post, Invoices, InvoiceBody(type));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("FACTURA_INVALIDA", await Code(response));
            Assert.Contains("type", await Fields(response));
        }

        // Una orden es de reparación: otro tipo no se mezcla.
        var mixed = await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Electronics", b => b["orderId"] = orderId));
        Assert.Equal(HttpStatusCode.BadRequest, mixed.StatusCode);
        Assert.Contains("type", await Fields(mixed));
    }

    [Fact]
    public async Task FAC_01_an_unknown_order_is_not_found()
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Post, Invoices, new Dictionary<string, object?> { ["orderId"] = Guid.NewGuid(), ["lines"] = FiveThousand });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("ORDEN_NO_ENCONTRADA", await Code(response));
    }

    [Fact]
    public async Task FAC_01_only_the_area_users_use_invoices()
    {
        using var api = await CreateOrders();

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Client.PostAsync(Invoices, JsonContent.Create(InvoiceBody()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(api, HttpMethod.Post, Invoices, InvoiceBody(), "Salesperson")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(api, HttpMethod.Get, Invoices, role: "Salesperson")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(api, HttpMethod.Post, Invoices, InvoiceBody(), "Administrator")).StatusCode);
    }

    [Fact]
    public async Task FAC_01_an_unknown_invoice_is_not_found_with_its_fixed_code()
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Get, $"{Invoices}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FACTURA_NO_ENCONTRADA", await Code(response));
    }

    [Fact]
    public async Task FAC_01_a_draft_can_be_edited_until_it_is_issued()
    {
        using var api = await CreateOrders();
        var id = await NewDraftId(api);

        var response = await Send(api, HttpMethod.Put, $"{Invoices}/{id}", new
        {
            customerName = "Pedro Santos", customerEmail = "pedro@correo.com", customerPhone = "8495550102",
            lines = new[] { Line("Cámara", 1, 18500m) }, discount = 500, travelFee = 0,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invoice = await Json(response);
        Assert.Equal("Pedro Santos", invoice.GetProperty("customerName").GetString());
        Assert.Equal("8495550102", invoice.GetProperty("customerPhone").GetString());
        Assert.Equal(18000m, Money(invoice, "total"));
        Assert.Single(invoice.GetProperty("lines").EnumerateArray());
    }

    // ---- FAC-02 ----

    [Theory]
    [InlineData("Electronics")]
    [InlineData("NewEquipment")]
    [InlineData("Repair")]
    public async Task FAC_02_every_type_accepts_blank_lines_and_they_do_not_touch_inventory(string type)
    {
        using var api = await CreateOrders();

        var invoice = await NewDraft(api, InvoiceBody(type, b => b["lines"] = new[] { Line("Mano de obra", 1, 800m), Line("Cable suelto", 3, 120m) }));

        var lines = invoice.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Equal(360m, lines[1].GetProperty("total").GetDecimal());
        // Sin catálogo (llega en 020): la línea en blanco no apunta a ningún producto.
        var linked = await Query(api, db => db.Database.SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM \"InvoiceLines\" WHERE \"ProductId\" IS NOT NULL").SingleAsync());
        Assert.Equal(0, linked);
    }

    [Theory]
    [InlineData("", 1, 100)]
    [InlineData("Cable", 0, 100)]
    [InlineData("Cable", 1, -5)]
    public async Task FAC_02_an_invalid_line_is_rejected(string description, int quantity, decimal price)
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Electronics", b => b["lines"] = new[] { Line(description, quantity, price) }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("FACTURA_INVALIDA", await Code(response));
        Assert.Contains("lines", await Fields(response));
    }

    // ---- FAC-03 ----

    [Fact]
    public async Task FAC_03_the_total_is_lines_plus_distance_minus_discount()
    {
        using var api = await CreateOrders();

        var invoice = await NewDraft(api, InvoiceBody("NewEquipment", b =>
        {
            b["lines"] = new[] { Line("Intercomunicador", 2, 1000m), Line("Cable", 1, 1000m) };
            b["travelFee"] = 350; b["discount"] = 100;
        }));

        Assert.Equal(3000m, Money(invoice, "subtotal"));
        Assert.Equal(350m, Money(invoice, "travelFee"));
        Assert.Equal(100m, Money(invoice, "discount"));
        Assert.Equal(3250m, Money(invoice, "total"));
    }

    [Fact]
    public async Task FAC_03_a_discount_greater_than_the_amount_is_rejected()
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Post, Invoices, InvoiceBody("Electronics", b => b["discount"] = 1000.01m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("FACTURA_INVALIDA", await Code(response));
        Assert.Contains("discount", await Fields(response));
        Assert.Equal(0, await Query(api, db => db.Database.SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM \"Invoices\"").SingleAsync()));
    }

    [Fact]
    public async Task FAC_03_a_discount_equal_to_the_amount_leaves_a_zero_total()
    {
        using var api = await CreateOrders();

        var invoice = await NewDraft(api, InvoiceBody("Electronics", b => b["discount"] = 1000));

        Assert.Equal(0m, Money(invoice, "total"));
    }

    [Theory]
    [InlineData("Repair")]
    [InlineData("Electronics")]
    public async Task FAC_03_only_the_purchase_of_equipment_adds_distance(string type)
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Post, Invoices, InvoiceBody(type, b => b["travelFee"] = 350));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("travelFee", await Fields(response));
    }

    // ---- FAC-04 ----

    [Fact]
    public async Task FAC_04_a_paid_visit_is_discounted_in_full()
    {
        using var api = await CreateOrders();
        var orderId = await RepairOrder(api, visitPaid: true);

        var invoice = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });

        Assert.Equal(5000m, Money(invoice, "subtotal"));
        Assert.Equal(1420m, Money(invoice, "evaluationDiscount"));
        Assert.Equal(3580m, Money(invoice, "total"));
    }

    [Fact]
    public async Task FAC_04_an_unpaid_visit_is_not_charged_apart()
    {
        using var api = await CreateOrders();
        var orderId = await RepairOrder(api, visitPaid: false);

        var invoice = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });

        Assert.Equal(0m, Money(invoice, "evaluationDiscount"));
        Assert.Equal(5000m, Money(invoice, "total"));
    }

    [Fact]
    public async Task FAC_04_the_discount_of_an_order_is_used_by_a_single_invoice_and_voiding_frees_it()
    {
        using var api = await CreateOrders();
        var orderId = await RepairOrder(api, visitPaid: true);
        var first = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });
        var firstId = first.GetProperty("id").GetGuid();

        var second = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });
        Assert.Equal(0m, Money(second, "evaluationDiscount"));
        Assert.Equal(5000m, Money(second, "total"));

        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Post, $"{Invoices}/{firstId}/void", new { reason = "Se hizo con otro cliente" })).StatusCode);

        var third = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });
        Assert.Equal(1420m, Money(third, "evaluationDiscount"));
        // Al emitir la segunda se vuelve a calcular: ahora el descuento está libre... pero la tercera ya lo tiene.
        var issued = await Issue(api, second.GetProperty("id").GetGuid());
        Assert.Equal(0m, Money(issued, "evaluationDiscount"));
    }

    [Fact]
    public async Task FAC_04_the_discount_never_exceeds_what_is_left_to_pay()
    {
        using var api = await CreateOrders();
        var orderId = await RepairOrder(api, visitPaid: true);

        var invoice = await NewDraft(api, new() { ["orderId"] = orderId, ["lines"] = new[] { Line("Revisión", 1, 1000m) } });

        Assert.Equal(1000m, Money(invoice, "evaluationDiscount"));
        Assert.Equal(0m, Money(invoice, "total"));
    }

    // ---- FAC-05 ----

    [Fact]
    public async Task FAC_05_issuing_needs_a_customer_and_at_least_one_line()
    {
        using var api = await CreateOrders();
        var noLines = await NewDraftId(api, InvoiceBody("Electronics", b => b["lines"] = Array.Empty<object>()));
        var noCustomer = await NewDraftId(api, InvoiceBody("Electronics", b => { b["customerName"] = null; b["customerEmail"] = null; b["customerPhone"] = null; }));

        var first = await Send(api, HttpMethod.Post, $"{Invoices}/{noLines}/issue");
        var second = await Send(api, HttpMethod.Post, $"{Invoices}/{noCustomer}/issue");

        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal("FACTURA_INVALIDA", await Code(first));
        Assert.Contains("lines", await Fields(first));
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal(new[] { "customerName", "customerEmail", "customerPhone" }, await Fields(second));
        Assert.Equal("Draft", (await Get(api, noLines)).GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, (await Get(api, noCustomer)).GetProperty("number").ValueKind);
    }

    [Fact]
    public async Task FAC_05_issuing_assigns_the_next_number_and_freezes_the_data()
    {
        using var api = await CreateOrders();
        var firstId = await NewDraftId(api);
        var secondId = await NewDraftId(api);

        var first = await Issue(api, firstId);
        var second = await Issue(api, secondId);

        Assert.Equal("0001", first.GetProperty("number").GetString());
        Assert.Equal("Issued", first.GetProperty("status").GetString());
        Assert.Equal("0002", second.GetProperty("number").GetString());
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("issuedAt").ValueKind);
    }

    [Fact]
    public async Task FAC_05_an_issued_invoice_cannot_be_edited_nor_issued_again()
    {
        using var api = await CreateOrders();
        var id = await Issued(api);

        var edit = await Send(api, HttpMethod.Put, $"{Invoices}/{id}", new { customerName = "Otra", lines = new[] { Line() } });
        var again = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/issue");

        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal("FACTURA_NO_EDITABLE", await Code(edit));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("FACTURA_NO_EDITABLE", await Code(again));
        Assert.Equal("Marta Ruiz", (await Get(api, id)).GetProperty("customerName").GetString());
    }

    [Fact]
    public async Task FAC_05_issuing_registers_the_customer_so_it_can_be_found_again()
    {
        using var api = await CreateOrders();
        await Issued(api);

        var customers = await Query(api, db => db.Customers.Where(c => c.NormalizedEmail == "marta@correo.com").CountAsync());

        Assert.Equal(1, customers);
    }

    // ---- FAC-06 ----

    [Fact]
    public async Task FAC_06_a_partial_payment_leaves_the_balance_and_the_status_follows()
    {
        using var api = await CreateOrders();
        var id = await Issued(api, 3580m);

        var partial = await Pay(api, id, 2000m);

        Assert.Equal(HttpStatusCode.OK, partial.StatusCode);
        var invoice = await Json(partial);
        Assert.Equal("PartiallyPaid", invoice.GetProperty("status").GetString());
        Assert.Equal(2000m, Money(invoice, "paid"));
        Assert.Equal(1580m, Money(invoice, "balance"));
        Assert.Single(invoice.GetProperty("payments").EnumerateArray());

        var rest = await Json(await Pay(api, id, 1580m, "Transfer"));
        Assert.Equal("Paid", rest.GetProperty("status").GetString());
        Assert.Equal(0m, Money(rest, "balance"));
        Assert.Equal(2, rest.GetProperty("payments").GetArrayLength());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(3580.01)]
    public async Task FAC_06_a_payment_of_zero_or_more_than_the_balance_is_rejected(double amount)
    {
        using var api = await CreateOrders();
        var id = await Issued(api, 3580m);

        var response = await Pay(api, id, (decimal)amount);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PAGO_INVALIDO", await Code(response));
        Assert.Contains("amount", await Fields(response));
        var invoice = await Get(api, id);
        Assert.Equal("Issued", invoice.GetProperty("status").GetString());
        Assert.Equal(0, invoice.GetProperty("payments").GetArrayLength());
    }

    [Fact]
    public async Task FAC_06_the_payment_is_cash_or_transfer_only()
    {
        using var api = await CreateOrders();
        var id = await Issued(api, 1000m);

        var response = await Pay(api, id, 100m, "Card");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PAGO_INVALIDO", await Code(response));
        Assert.Contains("method", await Fields(response));
    }

    [Fact]
    public async Task FAC_06_a_draft_or_a_voided_invoice_receives_no_payments()
    {
        using var api = await CreateOrders();
        var draft = await NewDraftId(api);
        var voided = await Issued(api);
        await Send(api, HttpMethod.Post, $"{Invoices}/{voided}/void", new { reason = "Duplicada" });

        foreach (var id in new[] { draft, voided })
        {
            var response = await Pay(api, id, 100m);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("ESTADO_INVALIDO", await Code(response));
        }
    }

    [Fact]
    public async Task FAC_06_invoice_payments_do_not_count_as_the_payment_of_the_order_visit()
    {
        using var api = await CreateOrders();
        var orderId = await RepairOrder(api, visitPaid: false);
        var id = await NewDraftId(api, new() { ["orderId"] = orderId, ["lines"] = FiveThousand });
        await Issue(api, id);
        await Pay(api, id, 500m);

        var orderPayments = await Query(api, db => db.Payments.Where(p => p.OrderId == orderId).CountAsync());

        Assert.Equal(0, orderPayments);
    }

    // ---- FAC-07 ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task FAC_07_voiding_without_a_reason_is_rejected_and_the_status_stays(string? reason)
    {
        using var api = await CreateOrders();
        var id = await Issued(api);

        var response = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/void", new { reason });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("MOTIVO_REQUERIDO", await Code(response));
        Assert.Equal("Issued", (await Get(api, id)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task FAC_07_a_voided_invoice_keeps_its_number_and_leaves_the_totals()
    {
        using var api = await CreateOrders();
        var keep = await Issued(api, 2000m);
        var gone = await Issued(api, 1000m);
        await Pay(api, gone, 400m);

        var response = await Send(api, HttpMethod.Post, $"{Invoices}/{gone}/void", new { reason = "Cliente equivocado" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invoice = await Json(response);
        Assert.Equal("Voided", invoice.GetProperty("status").GetString());
        Assert.Equal("0002", invoice.GetProperty("number").GetString());
        Assert.Equal("Cliente equivocado", invoice.GetProperty("voidReason").GetString());
        var list = await Json(await Send(api, HttpMethod.Get, Invoices));
        var summary = list.GetProperty("summary");
        Assert.Equal(2000m, summary.GetProperty("billed").GetDecimal());
        Assert.Equal(0m, summary.GetProperty("collected").GetDecimal());
        Assert.Equal(2000m, summary.GetProperty("pending").GetDecimal());
        Assert.Equal(2, list.GetProperty("items").GetArrayLength());
        Assert.NotEqual(Guid.Empty, keep);
    }

    [Fact]
    public async Task FAC_07_a_voided_invoice_cannot_be_voided_again()
    {
        using var api = await CreateOrders();
        var id = await Issued(api);
        await Send(api, HttpMethod.Post, $"{Invoices}/{id}/void", new { reason = "Duplicada" });

        var response = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/void", new { reason = "Otra vez" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(response));
    }

    // ---- Listado y resumen del mes ----

    [Fact]
    public async Task The_list_filters_by_status_and_searches_and_the_summary_counts_only_this_month()
    {
        using var api = await CreateOrders();
        var paid = await Issued(api, 3000m, b => b["customerName"] = "Pedro Santos");
        await Pay(api, paid, 3000m);
        var partial = await Issued(api, 4000m, b => b["customerName"] = "Ana Pérez");
        await Pay(api, partial, 1000m);
        await Issued(api, 500m, b => b["customerName"] = "Luis Gil");
        await NewDraftId(api, InvoiceBody("Repair", b => b["customerName"] = "José Marte"));

        var all = await Json(await Send(api, HttpMethod.Get, Invoices));
        var unpaid = await Json(await Send(api, HttpMethod.Get, $"{Invoices}?status=Unpaid"));
        var drafts = await Json(await Send(api, HttpMethod.Get, $"{Invoices}?status=Draft"));
        var search = await Json(await Send(api, HttpMethod.Get, $"{Invoices}?search=pedro"));
        var byNumber = await Json(await Send(api, HttpMethod.Get, $"{Invoices}?search=0002"));

        Assert.Equal(4, all.GetProperty("items").GetArrayLength());
        Assert.Equal(2, unpaid.GetProperty("items").GetArrayLength());
        Assert.Equal("Draft", drafts.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, drafts.GetProperty("items")[0].GetProperty("number").ValueKind);
        Assert.Equal("Pedro Santos", Assert.Single(search.GetProperty("items").EnumerateArray()).GetProperty("customerName").GetString());
        Assert.Equal("Ana Pérez", Assert.Single(byNumber.GetProperty("items").EnumerateArray()).GetProperty("customerName").GetString());
        var summary = all.GetProperty("summary");
        Assert.Equal("2026-03", summary.GetProperty("month").GetString());
        Assert.Equal(7500m, summary.GetProperty("billed").GetDecimal());
        Assert.Equal(4000m, summary.GetProperty("collected").GetDecimal());
        Assert.Equal(3500m, summary.GetProperty("pending").GetDecimal());
    }

    [Fact]
    public async Task An_unknown_status_filter_is_rejected()
    {
        using var api = await CreateOrders();

        var response = await Send(api, HttpMethod.Get, $"{Invoices}?status=Nope");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
    }

    // ---- SEG-03 ----

    [Fact]
    public async Task The_important_steps_of_an_invoice_are_recorded_in_the_history()
    {
        using var api = await CreateOrders();
        var id = await Issued(api, 1000m);
        await Pay(api, id, 400m);
        await Send(api, HttpMethod.Post, $"{Invoices}/{id}/void", new { reason = "Duplicada" });

        var actions = await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Invoice" && a.EntityId == id.ToString()).Select(a => a.Action).ToListAsync());

        Assert.Equal(new[] { "Created", "Issued", "PaymentRegistered", "Voided" }.Order(), actions.Order());
    }
}
