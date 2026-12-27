using System.Net;
using System.Text.Json;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Orders;

/// <summary>
/// EQU-06 y EQU-07 (022): el pago inicial, En camino, Instalada, el resto contra entrega y el cierre con saldo cero. Hoy es martes 10 de marzo de 2026.
/// La compra de la prueba: dos videoporteros de RD$6,500 sin tarifa por distancia (EQU-06 de 021: la instalación no cobra distancia) = RD$13,000.
/// </summary>
public class InitialPaymentTests : EquipmentTestBase
{
    private const decimal Total = 13000m;

    private static async Task<(OrdersApi Api, Placed Order, Guid ProductId)> Approved(bool approve = true)
    {
        var api = await CreateOrders();
        var product = await NewProduct(api);
        var order = await PlaceOrder(api, [Item(product, 2)]);
        if (approve) Assert.Equal(HttpStatusCode.OK, (await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve")).StatusCode);
        return (api, order, product);
    }

    private static Task<HttpResponseMessage> InitialPayment(OrdersApi api, Guid id, object? amount, string? method = "Cash", string role = "Technician")
        => Panel(api, HttpMethod.Post, $"/{id}/initial-payment", new { amount, method }, role);

    private static Task<HttpResponseMessage> SetStatus(OrdersApi api, Guid id, string? status, string role = "Technician")
        => Panel(api, HttpMethod.Post, $"/{id}/status", new { status }, role);

    private static Task<HttpResponseMessage> PayRest(OrdersApi api, Guid id, decimal amount, string? method = "Cash")
        => Panel(api, HttpMethod.Post, $"/{id}/payments", new { amount, method });

    private static async Task<JsonElement> Detail(OrdersApi api, Guid id) => await Json(await Panel(api, HttpMethod.Get, $"/{id}"));

    private static Task<OrderStatus> StatusOf(OrdersApi api, Guid id) => Query(api, db => db.Orders.Where(o => o.Id == id).Select(o => o.Status).SingleAsync());

    private static async Task<(int Payments, int Invoices)> Counts022(OrdersApi api)
        => await Query(api, async db => (await db.Payments.CountAsync(), await db.Invoices.CountAsync()));

    private static async Task<JsonElement> InvoiceOf(OrdersApi api, Guid orderId)
    {
        var invoiceId = await Query(api, db => db.Orders.Where(o => o.Id == orderId).Select(o => o.InvoiceId).SingleAsync());
        var response = await api.Client.SendAsync(Request(HttpMethod.Get, $"/v1/panel/invoices/{invoiceId}", "Administrator"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    // ---- EQU-06 ----

    [Fact]
    public async Task EQU_06_marking_en_route_without_the_initial_payment_is_rejected_and_the_order_stays_approved()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var response = await SetStatus(api, order.Id, "EnRoute");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PAGO_INICIAL_REQUERIDO", await Code(response));
        Assert.Equal(OrderStatus.Confirmed, await StatusOf(api, order.Id));
    }

    [Fact]
    public async Task EQU_06_after_the_initial_payment_the_order_can_go_en_route_and_then_be_installed()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var paid = await InitialPayment(api, order.Id, 5000m);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal("Confirmed", (await Json(paid)).GetProperty("status").GetString());

        var enRoute = await SetStatus(api, order.Id, "EnRoute");
        Assert.Equal(HttpStatusCode.OK, enRoute.StatusCode);
        Assert.Equal("EnRoute", (await Json(enRoute)).GetProperty("status").GetString());
        var installed = await SetStatus(api, order.Id, "Installed");
        Assert.Equal(HttpStatusCode.OK, installed.StatusCode);
        Assert.Equal("Installed", (await Json(installed)).GetProperty("status").GetString());
        Assert.Equal(OrderStatus.Installed, await StatusOf(api, order.Id));
    }

    [Fact]
    public async Task EQU_06_the_initial_payment_is_received_only_with_the_order_approved()
    {
        var (api, order, _) = await Approved(approve: false);
        using var scope = api;

        var pending = await InitialPayment(api, order.Id, 5000m);

        Assert.Equal(HttpStatusCode.Conflict, pending.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(pending));
        Assert.Equal((0, 0), await Counts022(api));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-100.0)]
    [InlineData(13000.01)]
    [InlineData(100.555)]
    [InlineData(null)]
    public async Task EQU_06_an_amount_of_zero_negative_over_the_total_or_missing_is_rejected_and_nothing_is_saved(double? amount)
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var response = await InitialPayment(api, order.Id, amount is null ? null : (decimal)amount.Value);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PAGO_INVALIDO", await Code(response));
        Assert.Equal(["amount"], await Fields(response));
        Assert.Equal((0, 0), await Counts022(api));
        Assert.Null(await Query(api, db => db.Orders.Where(o => o.Id == order.Id).Select(o => o.InitialPaymentAmount).SingleAsync()));
    }

    [Fact]
    public async Task EQU_06_a_payment_method_other_than_cash_or_transfer_is_rejected()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var response = await InitialPayment(api, order.Id, 5000m, "Card");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("PAGO_INVALIDO", await Code(response));
        Assert.Equal(["method"], await Fields(response));
        Assert.Equal((0, 0), await Counts022(api));
    }

    [Fact]
    public async Task EQU_06_the_initial_payment_can_be_the_whole_total_and_can_be_a_transfer()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, Total, "Transfer")).StatusCode);

        var invoice = await InvoiceOf(api, order.Id);
        Assert.Equal(("Paid", 0m), (invoice.GetProperty("status").GetString(), invoice.GetProperty("balance").GetDecimal()));
        Assert.Equal("Transfer", invoice.GetProperty("payments")[0].GetProperty("method").GetString());
    }

    [Fact]
    public async Task EQU_06_a_second_initial_payment_is_rejected()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);

        var second = await InitialPayment(api, order.Id, 1000m);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(second));
        Assert.Equal((1, 1), await Counts022(api));
    }

    [Theory]
    [InlineData("Technician", HttpStatusCode.OK)]
    [InlineData("Administrator", HttpStatusCode.OK)]
    [InlineData("Salesperson", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    public async Task EQU_06_the_initial_payment_and_the_status_are_for_the_technician_and_the_administrator_only(string? role, HttpStatusCode expected)
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var payment = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{order.Id}/initial-payment", role, new { amount = 5000m, method = "Cash" }));
        var status = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/orders/{order.Id}/status", role, new { status = "EnRoute" }));

        Assert.Equal(expected, payment.StatusCode);
        Assert.Equal(expected, status.StatusCode);
        if (expected != HttpStatusCode.OK) Assert.Equal((0, 0), await Counts022(api));
    }

    [Fact]
    public async Task EQU_06_a_repair_order_has_no_initial_payment_and_no_en_route()
    {
        using var api = await CreateOrders();
        var created = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Panel(api, HttpMethod.Post, $"/{id}/appointment/approve")).StatusCode);

        var payment = await InitialPayment(api, id, 500m);
        var enRoute = await SetStatus(api, id, "EnRoute");

        foreach (var response in new[] { payment, enRoute })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("ESTADO_INVALIDO", await Code(response));
        }

        Assert.Equal((0, 0), await Counts022(api));
        Assert.Equal(OrderStatus.Confirmed, await StatusOf(api, id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Closed")]
    [InlineData("Banana")]
    public async Task EQU_06_a_status_other_than_en_route_or_installed_is_a_bad_request(string? status)
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var response = await SetStatus(api, order.Id, status);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
        Assert.Equal(["status"], await Fields(response));
    }

    [Fact]
    public async Task EQU_06_the_other_transitions_are_invalid_state()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);

        var skipped = await SetStatus(api, order.Id, "Installed"); // Confirmed → Installed
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "EnRoute")).StatusCode);
        var again = await SetStatus(api, order.Id, "EnRoute"); // EnRoute → EnRoute

        foreach (var response in new[] { skipped, again })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("ESTADO_INVALIDO", await Code(response));
        }

        Assert.Equal(OrderStatus.EnRoute, await StatusOf(api, order.Id));
    }

    [Fact]
    public async Task EQU_06_an_unknown_order_is_not_found()
    {
        using var api = await CreateOrders();

        var response = await InitialPayment(api, Guid.NewGuid(), 100m);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("ORDEN_NO_ENCONTRADA", await Code(response));
    }

    // ---- EQU-07 ----

    [Fact]
    public async Task EQU_07_an_initial_payment_of_5000_on_a_total_of_13000_leaves_a_balance_of_8000_and_the_order_cannot_be_closed()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var paid = await Json(await InitialPayment(api, order.Id, 5000m));

        var summary = paid.GetProperty("paymentSummary");
        Assert.Equal((Total, 5000m, 8000m, 5000m), (summary.GetProperty("total").GetDecimal(), summary.GetProperty("paid").GetDecimal(), summary.GetProperty("balance").GetDecimal(), summary.GetProperty("initialAmount").GetDecimal()));
        var close = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");
        Assert.Equal(HttpStatusCode.Conflict, close.StatusCode);
        var error = await Json(close);
        Assert.Equal("SALDO_PENDIENTE", error.GetProperty("code").GetString());
        Assert.Equal(8000m, error.GetProperty("data").GetProperty("balance").GetDecimal());
        Assert.Equal(OrderStatus.Confirmed, await StatusOf(api, order.Id));
    }

    [Fact]
    public async Task EQU_07_the_invoice_is_a_new_equipment_invoice_issued_with_the_initial_payment_as_its_first_payment()
    {
        var (api, order, product) = await Approved();
        using var scope = api;

        var paid = await Json(await InitialPayment(api, order.Id, 5000m));

        var invoice = await InvoiceOf(api, order.Id);
        Assert.Equal(("NewEquipment", "PartiallyPaid", order.Id), (invoice.GetProperty("type").GetString(), invoice.GetProperty("status").GetString(), invoice.GetProperty("orderId").GetGuid()));
        Assert.Equal((Total, 5000m, 8000m, 0m), (invoice.GetProperty("total").GetDecimal(), invoice.GetProperty("paid").GetDecimal(), invoice.GetProperty("balance").GetDecimal(), invoice.GetProperty("travelFee").GetDecimal()));
        Assert.Equal("0001", invoice.GetProperty("number").GetString());
        var line = Assert.Single(invoice.GetProperty("lines").EnumerateArray());
        Assert.Equal(("Videoportero Kocom", 2, 6500m, product), (line.GetProperty("description").GetString(), line.GetProperty("quantity").GetInt32(), line.GetProperty("unitPrice").GetDecimal(), line.GetProperty("productId").GetGuid()));
        Assert.Equal("Ana Pérez", invoice.GetProperty("customerName").GetString());
        var payment = Assert.Single(invoice.GetProperty("payments").EnumerateArray());
        Assert.Equal((5000m, "Cash"), (payment.GetProperty("amount").GetDecimal(), payment.GetProperty("method").GetString()));
        var summary = paid.GetProperty("paymentSummary");
        Assert.Equal((invoice.GetProperty("id").GetGuid(), "0001", "PartiallyPaid"), (summary.GetProperty("invoiceId").GetGuid(), summary.GetProperty("invoiceNumber").GetString(), summary.GetProperty("invoiceStatus").GetString()));
        var stored = await Query(api, db => db.Payments.SingleAsync());
        Assert.Equal((order.Id, invoice.GetProperty("id").GetGuid()), (stored.OrderId, stored.InvoiceId));
    }

    [Fact]
    public async Task EQU_06_the_invoice_of_a_new_order_has_no_distance_line_and_the_same_total_as_the_order()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);

        var invoice = await InvoiceOf(api, order.Id);
        Assert.Equal((13000m, 0m, 1), (invoice.GetProperty("total").GetDecimal(), invoice.GetProperty("travelFee").GetDecimal(), invoice.GetProperty("lines").GetArrayLength()));
        Assert.Equal((await Query(api, db => db.Orders.Where(o => o.Id == order.Id).Select(o => o.Total).SingleAsync())), invoice.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task EQU_06_an_order_created_before_the_change_keeps_its_distance_fee_total_and_invoice_and_the_payments_use_the_saved_total()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        // Una orden anterior al cambio: con RD$420 de distancia y total de RD$13,420, tal como se guardaba.
        await Query(api, async db =>
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Orders\" SET \"DistanceFee\" = 420, \"Total\" = 13420");
            return 0;
        });

        var tooMuch = await InitialPayment(api, order.Id, 13420.01m);
        var paid = await Json(await InitialPayment(api, order.Id, 5000m));

        Assert.Equal("PAGO_INVALIDO", await Code(tooMuch));
        var summary = paid.GetProperty("paymentSummary");
        Assert.Equal((13420m, 5000m, 8420m), (summary.GetProperty("total").GetDecimal(), summary.GetProperty("paid").GetDecimal(), summary.GetProperty("balance").GetDecimal()));
        var invoice = await InvoiceOf(api, order.Id);
        Assert.Equal((13420m, 420m, 8420m), (invoice.GetProperty("total").GetDecimal(), invoice.GetProperty("travelFee").GetDecimal(), invoice.GetProperty("balance").GetDecimal()));
        var detail = await Detail(api, order.Id);
        Assert.Equal((420m, 13420m), (detail.GetProperty("distanceFee").GetDecimal(), detail.GetProperty("total").GetDecimal()));
        var tracked = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal((420m, 13420m), (tracked.GetProperty("distanceFee").GetDecimal(), tracked.GetProperty("total").GetDecimal()));
    }

    [Fact]
    public async Task EQU_07_the_invoice_does_not_discount_the_stock_a_second_time()
    {
        var (api, order, product) = await Approved();
        using var scope = api;
        Assert.Equal(3, await StockOf(api, product)); // 5 - 2 al ordenar (EQU-05)

        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);

        Assert.Equal(3, await StockOf(api, product));
        Assert.False(await Query(api, db => db.Invoices.Select(i => i.InventoryDeducted).SingleAsync()));
    }

    [Fact]
    public async Task EQU_07_if_the_invoice_cannot_be_issued_the_payment_is_not_registered()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        // El correo del cliente quedó inválido: la factura no se puede emitir.
        await Query(api, async db =>
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Customers\" SET \"Email\" = 'no-es-un-correo'");
            return 0;
        });

        var response = await InitialPayment(api, order.Id, 5000m);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("FACTURA_INVALIDA", await Code(response));
        Assert.Equal((0, 0), await Counts022(api));
        Assert.Null(await Query(api, db => db.Orders.Where(o => o.Id == order.Id).Select(o => o.InitialPaymentAmount).SingleAsync()));
    }

    [Fact]
    public async Task EQU_07_the_rest_is_registered_on_the_order_and_on_the_invoice_and_cannot_pass_the_balance()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);

        var over = await PayRest(api, order.Id, 8000.01m);
        var zero = await PayRest(api, order.Id, 0m);
        var rest = await PayRest(api, order.Id, 3000m, "Transfer");

        foreach (var response in new[] { over, zero })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("PAGO_INVALIDO", await Code(response));
            Assert.Equal(["amount"], await Fields(response));
        }

        Assert.Equal(HttpStatusCode.OK, rest.StatusCode);
        var summary = (await Json(rest)).GetProperty("paymentSummary");
        Assert.Equal((8000m, 5000m, "PartiallyPaid"), (summary.GetProperty("paid").GetDecimal(), summary.GetProperty("balance").GetDecimal(), summary.GetProperty("invoiceStatus").GetString()));
        var invoice = await InvoiceOf(api, order.Id);
        Assert.Equal((8000m, 5000m, 2), (invoice.GetProperty("paid").GetDecimal(), invoice.GetProperty("balance").GetDecimal(), invoice.GetProperty("payments").GetArrayLength()));
        Assert.Equal(2, (await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"))).GetProperty("payments").GetArrayLength());
        Assert.Equal(2, await Query(api, db => db.Payments.CountAsync(p => p.OrderId == order.Id && p.InvoiceId != null)));
    }

    [Fact]
    public async Task EQU_07_the_rest_cannot_be_registered_before_the_initial_payment()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var response = await PayRest(api, order.Id, 1000m);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PAGO_INICIAL_REQUERIDO", await Code(response));
        Assert.Equal((0, 0), await Counts022(api));
    }

    [Fact]
    public async Task EQU_07_settling_the_invoice_marks_it_paid_and_the_order_closes_only_from_installed()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PayRest(api, order.Id, 8000m)).StatusCode);
        Assert.Equal("Paid", (await InvoiceOf(api, order.Id)).GetProperty("status").GetString());

        var fromApproved = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "EnRoute")).StatusCode);
        var fromEnRoute = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");
        foreach (var response in new[] { fromApproved, fromEnRoute })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("ESTADO_INVALIDO", await Code(response));
        }

        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "Installed")).StatusCode);
        var closed = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");

        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal("Closed", (await Json(closed)).GetProperty("status").GetString());
        var stored = await Query(api, db => db.Orders.SingleAsync());
        Assert.Equal(OrderStatus.Closed, stored.Status);
        Assert.NotNull(stored.ClosedAtUtc);
    }

    [Fact]
    public async Task EQU_07_an_installed_order_with_a_balance_cannot_be_closed()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "EnRoute")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "Installed")).StatusCode);

        var close = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");

        Assert.Equal(HttpStatusCode.Conflict, close.StatusCode);
        Assert.Equal("SALDO_PENDIENTE", await Code(close));
        Assert.Equal(OrderStatus.Installed, await StatusOf(api, order.Id));
    }

    [Fact]
    public async Task EQU_07_a_payment_made_on_the_invoice_itself_also_reduces_the_balance_of_the_order()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);
        var invoiceId = (await InvoiceOf(api, order.Id)).GetProperty("id").GetGuid();

        var direct = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/invoices/{invoiceId}/payments", "Administrator", new { amount = 8000m, method = "Cash" }));

        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        var summary = (await Detail(api, order.Id)).GetProperty("paymentSummary");
        Assert.Equal((13000m, 0m, "Paid"), (summary.GetProperty("paid").GetDecimal(), summary.GetProperty("balance").GetDecimal(), summary.GetProperty("invoiceStatus").GetString()));
    }

    [Fact]
    public async Task EQU_07_the_detail_of_an_equipment_order_without_the_initial_payment_shows_the_whole_balance()
    {
        var (api, order, _) = await Approved();
        using var scope = api;

        var detail = await Detail(api, order.Id);

        var summary = detail.GetProperty("paymentSummary");
        Assert.Equal((Total, 0m, Total), (summary.GetProperty("total").GetDecimal(), summary.GetProperty("paid").GetDecimal(), summary.GetProperty("balance").GetDecimal()));
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("initialAmount").ValueKind);
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("invoiceId").ValueKind);
    }

    [Fact]
    public async Task EQU_07_the_detail_of_a_repair_has_no_payment_summary()
    {
        using var api = await CreateOrders();
        var created = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));

        var detail = await Detail(api, created.GetProperty("id").GetGuid());

        Assert.Equal(JsonValueKind.Null, detail.GetProperty("paymentSummary").ValueKind);
    }

    // ---- Seguimiento, lista y cancelación ----

    [Fact]
    public async Task The_customer_tracking_shows_en_route_and_installed_without_amounts_or_internal_data()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "EnRoute")).StatusCode);
        var enRoute = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "Installed")).StatusCode);
        var installed = await Json(await Track(api, HttpMethod.Get, order.Code));

        Assert.Equal(("EnRoute", "Installed"), (enRoute.GetProperty("status").GetString(), installed.GetProperty("status").GetString()));
        foreach (var tracked in new[] { enRoute, installed })
        {
            var names = tracked.EnumerateObject().Select(p => p.Name.ToLowerInvariant()).ToArray();
            Assert.DoesNotContain(names, n => n is "payments" or "paymentsummary" or "initialpaymentamount" || n.Contains("invoice") || n.Contains("balance") || n.Contains("paid") || n.Contains("note"));
            Assert.Equal(Total, tracked.GetProperty("total").GetDecimal());
        }
    }

    [Fact]
    public async Task The_panel_list_filters_the_new_statuses()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "EnRoute")).StatusCode);

        var enRoute = await Json(await Panel(api, HttpMethod.Get, "?status=EnRoute"));
        var installed = await Json(await Panel(api, HttpMethod.Get, "?status=Installed"));

        Assert.Equal(1, enRoute.GetArrayLength());
        Assert.Equal("EnRoute", enRoute[0].GetProperty("status").GetString());
        Assert.Equal(0, installed.GetArrayLength());
    }

    [Fact]
    public async Task Once_the_order_is_en_route_the_customer_cannot_cancel_from_the_tracking_page()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "EnRoute")).StatusCode);

        var tracked = await Json(await Track(api, HttpMethod.Get, order.Code));
        var cancel = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.False(tracked.GetProperty("canCancel").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(cancel));
        Assert.Equal(OrderStatus.EnRoute, await StatusOf(api, order.Id));
    }

    [Fact]
    public async Task An_open_order_en_route_or_installed_keeps_its_customer_data()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetStatus(api, order.Id, "EnRoute")).StatusCode);

        var erase = await api.Client.SendAsync(Request(HttpMethod.Delete, $"/v1/panel/orders/{order.Id}/customer-data", "Administrator", new { identityConfirmed = true }));

        Assert.Equal(HttpStatusCode.Conflict, erase.StatusCode);
        Assert.Equal("ORDEN_ABIERTA", await Code(erase));
    }

    [Fact]
    public async Task Once_the_initial_payment_is_received_the_customer_cannot_cancel_online_and_the_order_keeps_its_money()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);

        var tracked = await Json(await Track(api, HttpMethod.Get, order.Code));
        var cancel = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.False(tracked.GetProperty("canCancel").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
        Assert.Equal(OrderStatus.Confirmed, await StatusOf(api, order.Id));
    }

    [Fact]
    public async Task The_invoice_of_an_open_equipment_order_cannot_be_voided_so_the_order_never_gets_stuck_without_a_valid_invoice()
    {
        var (api, order, _) = await Approved();
        using var scope = api;
        Assert.Equal(HttpStatusCode.OK, (await InitialPayment(api, order.Id, 5000m)).StatusCode);
        var invoice = await InvoiceOf(api, order.Id);

        var voided = await api.Client.SendAsync(Request(HttpMethod.Post, $"/v1/panel/invoices/{invoice.GetProperty("id").GetString()}/void", "Administrator", new { reason = "Error" }));

        Assert.Equal(HttpStatusCode.Conflict, voided.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(voided));
        Assert.NotEqual("Voided", (await InvoiceOf(api, order.Id)).GetProperty("status").GetString());
    }
}
