using System.Net;
using System.Text.Json;
using Flt.Application.Orders;
using Flt.Domain.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Orders;

/// <summary>TIE-04 (026): la orden de tienda se entrega con el pago confirmado y nunca se cancela por falta de comprobante.</summary>
public class StoreDeliveryTests : ProofTestBase
{
    private static async Task<int> RunDaily(OrdersApi api)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPrivacyService>().EraseExpiredAsync(CancellationToken.None);
    }

    // ---- efectivo ----

    [Fact]
    public async Task TIE_04_delivering_a_cash_order_without_confirming_the_cash_is_refused_and_it_stays_pending()
    {
        var (api, _, order) = await CashOrder();
        using var _api = api;

        foreach (var body in new object?[] { null, new { }, new { cashReceived = false } })
        {
            var response = await Deliver(api, order.Id, body);
            Assert.Equal((HttpStatusCode.Conflict, "PAGO_REQUERIDO"), (response.StatusCode, await Code(response)));
        }

        var stored = await OrderOf(api, order.Id);
        Assert.Equal((OrderStatus.Pending, null), (stored.Status, stored.ClosedAtUtc));
        Assert.Empty(await PaymentsOf(api, order.Id));
    }

    [Fact]
    public async Task TIE_04_delivering_with_the_cash_received_registers_the_payment_and_closes_the_order()
    {
        var (api, phone, order) = await CashOrder();
        using var _api = api;

        var response = await Deliver(api, order.Id, new { cashReceived = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        Assert.Equal(("Closed", "Store"), (detail.GetProperty("status").GetString(), detail.GetProperty("type").GetString()));
        var stored = await OrderOf(api, order.Id);
        Assert.Equal((OrderStatus.Closed, true), (stored.Status, stored.ClosedAtUtc == api.Factory.Clock.UtcNow.UtcDateTime));
        var payment = Assert.Single(await PaymentsOf(api, order.Id));
        Assert.Equal((37000m, PaymentMethod.Cash, null), (payment.Amount, payment.Method, payment.ProofId));
        var shown = Assert.Single(detail.GetProperty("payments").EnumerateArray());
        Assert.Equal((37000m, "Cash"), (shown.GetProperty("amount").GetDecimal(), shown.GetProperty("method").GetString()));
        Assert.Equal(3, await StockOf(api, phone)); // lo vendido sigue descontado
        var entry = await Query(api, db => db.AuditEntries.AsNoTracking().SingleAsync(a => a.EntityType == "Order" && a.Action == "Delivered"));
        Assert.Equal(("Pending", "Closed"), (entry.OldValue, entry.NewValue));
    }

    [Fact]
    public async Task TIE_04_a_delivered_order_is_never_released_by_the_48_hour_task_and_keeps_its_stock()
    {
        var (api, phone, order) = await CashOrder();
        using var _api = api;
        Assert.Equal(HttpStatusCode.OK, (await Deliver(api, order.Id, new { cashReceived = true })).StatusCode);

        SetNow(api, PickupUtc.AddHours(49));
        var released = await RunRelease(api);

        Assert.Equal(0, released);
        Assert.Equal(OrderStatus.Closed, (await OrderOf(api, order.Id)).Status);
        Assert.Equal(3, await StockOf(api, phone));
        Assert.Empty(await Query(api, db => db.OutgoingEmails.Where(e => e.Template == Flt.Domain.EmailTemplate.StoreOrderReleased).ToListAsync()));
    }

    [Fact]
    public async Task TIE_04_a_delivered_order_is_erased_with_the_others_after_60_days_and_its_proof_goes_with_its_data()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);
        var proofId = await ProofIdOf(api, order.Id);
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, proofId, new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Deliver(api, order.Id)).StatusCode);
        var stored = Assert.Single(await ProofFiles(api));
        Assert.True(api.Storage.Objects.ContainsKey(stored.Key));

        SetNow(api, api.Factory.Clock.UtcNow.UtcDateTime.AddDays(59));
        Assert.Equal(0, await RunDaily(api));
        Assert.Single(await ProofsOf(api, order.Id));
        SetNow(api, api.Factory.Clock.UtcNow.UtcDateTime.AddDays(1));
        Assert.Equal(1, await RunDaily(api));

        // SEG-08: el comprobante (archivo y fila) se borra; el pago y la orden quedan como cuentas.
        Assert.Empty(await ProofsOf(api, order.Id));
        Assert.Empty(await ProofFiles(api));
        Assert.Empty(api.Storage.Objects);
        var payment = Assert.Single(await PaymentsOf(api, order.Id));
        Assert.Equal((37000m, proofId), (payment.Amount, payment.ProofId));
        Assert.Equal(HttpStatusCode.NotFound, (await Track(api, HttpMethod.Get, order.Code)).StatusCode);
    }

    [Fact]
    public async Task TIE_04_the_administrator_erasing_the_data_of_a_delivered_order_also_erases_its_proof()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code, Pdf(700), "t.pdf", "application/pdf");
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, await ProofIdOf(api, order.Id), new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Deliver(api, order.Id)).StatusCode);

        var erased = await api.Client.SendAsync(Request(HttpMethod.Delete, $"/v1/panel/orders/{order.Id}/customer-data", "Administrator", new { identityConfirmed = true }));

        Assert.Equal(HttpStatusCode.OK, erased.StatusCode);
        Assert.Empty(await ProofsOf(api, order.Id));
        Assert.Empty(await ProofFiles(api));
        Assert.Empty(api.Storage.Objects);
        Assert.Single(await PaymentsOf(api, order.Id));
    }

    // ---- transferencia ----

    [Fact]
    public async Task TIE_04_a_transfer_order_is_not_delivered_without_an_approved_proof_and_stays_pending()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;

        // Sin comprobante.
        var none = await Deliver(api, order.Id);
        Assert.Equal((HttpStatusCode.Conflict, "PAGO_REQUERIDO"), (none.StatusCode, await Code(none)));

        // Con uno por verificar, y con efectivo no se sustituye la transferencia.
        await UploadOk(api, order.Code);
        foreach (var body in new object?[] { null, new { cashReceived = true } })
        {
            var pending = await Deliver(api, order.Id, body);
            Assert.Equal((HttpStatusCode.Conflict, "PAGO_REQUERIDO"), (pending.StatusCode, await Code(pending)));
        }

        // Con uno rechazado.
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, await ProofIdOf(api, order.Id), new { approve = false, reason = "No se lee" })).StatusCode);
        var rejected = await Deliver(api, order.Id);
        Assert.Equal((HttpStatusCode.Conflict, "PAGO_REQUERIDO"), (rejected.StatusCode, await Code(rejected)));

        var stored = await OrderOf(api, order.Id);
        Assert.Equal((OrderStatus.Pending, null), (stored.Status, stored.ClosedAtUtc));
        Assert.Empty(await PaymentsOf(api, order.Id));
    }

    [Fact]
    public async Task TIE_04_with_the_proof_approved_the_transfer_order_is_delivered_and_closed()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);
        Assert.Equal(HttpStatusCode.OK, (await Verify(api, await ProofIdOf(api, order.Id), new { approve = true })).StatusCode);

        var response = await Deliver(api, order.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await OrderOf(api, order.Id);
        Assert.Equal((OrderStatus.Closed, true), (stored.Status, stored.ClosedAtUtc is not null));
        Assert.Single(await PaymentsOf(api, order.Id)); // el de la aprobación; entregar no suma otro
        var tracking = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal("Closed", tracking.GetProperty("status").GetString());
    }

    [Fact]
    public async Task TIE_04_a_transfer_order_with_a_pending_proof_is_released_by_the_48_hour_rule_never_by_the_proof()
    {
        var (api, phone, order) = await TransferOrder();
        using var _api = api;
        await UploadOk(api, order.Code);

        SetNow(api, PickupUtc.AddHours(48).AddSeconds(-1));
        Assert.Equal(0, await RunRelease(api));
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status); // con o sin comprobante, antes de la hora no pasa nada

        SetNow(api, PickupUtc.AddHours(48));
        Assert.Equal(1, await RunRelease(api));

        // Es la regla de 025, no una cancelación por el comprobante: libera la orden y devuelve la existencia.
        Assert.Equal(OrderStatus.Cancelled, (await OrderOf(api, order.Id)).Status);
        Assert.Equal(5, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_04_a_transfer_order_without_any_proof_just_waits_until_the_48_hour_rule()
    {
        var (api, _, order) = await TransferOrder();
        using var _api = api;

        SetNow(api, PickupUtc.AddHours(30)); // el comprobante nunca cancela la orden
        Assert.Equal(0, await RunRelease(api));

        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status);
    }

    // ---- reglas de la entrega ----

    [Fact]
    public async Task TIE_04_an_order_is_delivered_only_once()
    {
        var (api, _, order) = await CashOrder();
        using var _api = api;
        Assert.Equal(HttpStatusCode.OK, (await Deliver(api, order.Id, new { cashReceived = true })).StatusCode);

        var again = await Deliver(api, order.Id, new { cashReceived = true });

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (again.StatusCode, await Code(again)));
        Assert.Single(await PaymentsOf(api, order.Id));
    }

    [Fact]
    public async Task TIE_04_a_cancelled_order_is_not_delivered()
    {
        var (api, _, order) = await CashOrder();
        using var _api = api;
        Assert.Equal(HttpStatusCode.OK, (await Track(api, HttpMethod.Delete, order.Code, "/appointment")).StatusCode);

        var response = await Deliver(api, order.Id, new { cashReceived = true });

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Empty(await PaymentsOf(api, order.Id));
    }

    [Fact]
    public async Task TIE_04_an_order_past_its_48_hours_is_not_delivered_even_if_the_task_has_not_run()
    {
        var (api, phone, order) = await CashOrder();
        using var _api = api;
        SetNow(api, PickupUtc.AddHours(48));

        var response = await Deliver(api, order.Id, new { cashReceived = true });

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status);
        Assert.Empty(await PaymentsOf(api, order.Id));
        Assert.Equal(1, await RunRelease(api)); // la tarea la libera con su hora original
        Assert.Equal(5, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_04_repair_and_equipment_orders_are_not_delivered_here_and_do_not_change()
    {
        var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "1000");
        using var _api = api;
        var product = await NewProduct(api);
        var equipment = await PlaceOrder(api, [Item(product)]);
        var repair = await PlaceRepairOrder(api);

        foreach (var (id, role) in new[] { (equipment.Id, "Technician"), (repair, "Technician"), (equipment.Id, "Administrator") })
        {
            var response = await Deliver(api, id, new { cashReceived = true }, role);
            Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        }

        Assert.Empty(await Query(api, db => db.Payments.ToListAsync()));
        Assert.All(await Query(api, db => db.Orders.AsNoTracking().ToListAsync()), o => Assert.Equal(OrderStatus.Pending, o.Status));
    }

    private static async Task<Guid> PlaceRepairOrder(OrdersApi api)
    {
        var hold = await HoldId(api.Client, "10:00");
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), hold));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    // ---- permisos ----

    [Theory]
    [InlineData("Salesperson", true)]
    [InlineData("Administrator", true)]
    [InlineData("Technician", false)]
    public async Task TIE_04_only_the_electronics_area_delivers_a_store_order(string role, bool allowed)
    {
        var (api, _, order) = await CashOrder();
        using var _api = api;

        var response = await Deliver(api, order.Id, new { cashReceived = true }, role);

        if (allowed) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        else
        {
            Assert.Equal((HttpStatusCode.Forbidden, "ACCESO_DENEGADO"), (response.StatusCode, await Code(response)));
            Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status);
            Assert.Empty(await PaymentsOf(api, order.Id));
        }
    }

    [Fact]
    public async Task TIE_04_nobody_without_a_session_delivers()
    {
        var (api, _, order) = await CashOrder();
        using var _api = api;

        var response = await Deliver(api, order.Id, new { cashReceived = true }, role: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status);
    }

    [Fact]
    public async Task TIE_04_an_unknown_order_is_a_404()
    {
        using var api = await CreateStore();

        var response = await Deliver(api, Guid.NewGuid());

        Assert.Equal((HttpStatusCode.NotFound, "ORDEN_NO_ENCONTRADA"), (response.StatusCode, await Code(response)));
    }

    [Fact]
    public async Task TIE_04_the_delivered_orders_appear_in_the_list_with_the_closed_filter()
    {
        var (api, _, order) = await CashOrder();
        using var _api = api;
        Assert.Equal(HttpStatusCode.OK, (await Deliver(api, order.Id, new { cashReceived = true })).StatusCode);

        var closed = await Json(await Panel(api, HttpMethod.Get, "?status=Closed", role: "Salesperson"));
        var pending = await Json(await Panel(api, HttpMethod.Get, "?status=Pending", role: "Salesperson"));

        Assert.Equal(order.Id, Assert.Single(closed.EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Empty(pending.EnumerateArray());
    }
}
