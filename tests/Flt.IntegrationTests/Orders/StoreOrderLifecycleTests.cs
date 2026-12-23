using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Domain.Orders;
using Flt.Domain.Pickup;
using Flt.Emails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Orders;

/// <summary>025: el seguimiento, las cancelaciones, el cambio de hora y la liberación a las 48 horas (TIE-07) de una orden de tienda.</summary>
public class StoreOrderLifecycleTests : StoreTestBase
{
    private static async Task<(OrdersApi Api, Guid Phone, Guid Point, Placed Order)> Ordered(int stock = 5, int quantity = 2, int capacity = 2, Action<Dictionary<string, object?>>? change = null)
    {
        var api = await CreateStore();
        var phone = await NewElectronic(api, "Teléfono de prueba", 18500m, stock);
        var point = await NewPoint(api, capacity, name: "Punto Norte");
        var order = await PlaceStore(api, point, [Item(phone, quantity)], change: change);
        return (api, phone, point, order);
    }

    // ---- seguimiento (013) ----

    [Fact]
    public async Task TIE_03_the_tracking_shows_the_pickup_point_and_hour_the_lines_and_the_state_without_internal_data()
    {
        var (api, _, point, order) = await Ordered();
        using var _api = api;

        var response = await Track(api, HttpMethod.Get, order.Code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tracking = await Json(response);
        Assert.Equal(("Store", "Compra de electrónicos", "Pending", "0001", 37000m, "Cash", "", ""),
            (tracking.GetProperty("type").GetString(), tracking.GetProperty("service").GetString(), tracking.GetProperty("status").GetString(), tracking.GetProperty("number").GetString(),
             tracking.GetProperty("total").GetDecimal(), tracking.GetProperty("paymentMethod").GetString(), tracking.GetProperty("address").GetString(), tracking.GetProperty("city").GetString()));
        var pickup = tracking.GetProperty("pickup");
        Assert.Equal(("Punto Norte", "Calle Ficticia 123, Santo Domingo Este", "2026-03-11", "10:00", "11:00"),
            (pickup.GetProperty("pointName").GetString(), pickup.GetProperty("pointAddress").GetString(), pickup.GetProperty("date").GetString(), pickup.GetProperty("start").GetString(), pickup.GetProperty("end").GetString()));
        Assert.Equal(JsonValueKind.Null, tracking.GetProperty("appointment").ValueKind);
        Assert.Equal(JsonValueKind.Null, tracking.GetProperty("transferAccounts").ValueKind);
        Assert.True(tracking.GetProperty("canCancel").GetBoolean());
        var line = Assert.Single(tracking.GetProperty("lines").EnumerateArray());
        Assert.Equal(("Teléfono de prueba", 2, 18500m, 37000m), (line.GetProperty("name").GetString(), line.GetProperty("quantity").GetInt32(), line.GetProperty("unitPrice").GetDecimal(), line.GetProperty("subtotal").GetDecimal()));

        // Nada interno ni personal: ni celular, correo, notas, cliente, ubicación ni el identificador del punto.
        var names = tracking.EnumerateObject().Select(p => p.Name.ToLowerInvariant()).ToArray();
        foreach (var forbidden in new[] { "phone", "email", "notes", "customer", "latitude", "longitude", "id", "pickuppointid", "payments", "invoice" })
            Assert.DoesNotContain(forbidden, names);
        var raw = tracking.GetRawText();
        Assert.DoesNotContain("809", raw);
        Assert.DoesNotContain("ana@correo.com", raw);
        Assert.DoesNotContain(point.ToString(), raw);
    }

    [Fact]
    public async Task TIE_02_the_tracking_of_a_transfer_order_shows_the_active_accounts_only_while_it_waits()
    {
        using var api = await CreateStore();
        await NewAccount(api, "Banco Uno", "100-200-300", "FLT Technologies");
        await NewAccount(api, "Banco Viejo", "999-999-999", "Otro", active: false);
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);
        var order = await PlaceStore(api, point, [Item(phone)], change: b => b["paymentMethod"] = "Transfer");

        var waiting = await Json(await Track(api, HttpMethod.Get, order.Code));

        var account = Assert.Single(waiting.GetProperty("transferAccounts").GetProperty("accounts").EnumerateArray());
        Assert.Equal(("Banco Uno", "FLT Technologies", "100-200-300"), (account.GetProperty("bank").GetString(), account.GetProperty("holder").GetString(), account.GetProperty("number").GetString()));
        await Track(api, HttpMethod.Delete, order.Code, "/appointment");
        var cancelled = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal(JsonValueKind.Null, cancelled.GetProperty("transferAccounts").ValueKind);
    }

    [Fact]
    public async Task TIE_03_repair_and_equipment_tracking_did_not_change()
    {
        using var api = await CreateStore();
        var repair = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));
        var intercom = await NewProduct(api);
        var equipment = await PlaceOrder(api, [Item(intercom)], "12:00");

        foreach (var code in new[] { repair.GetProperty("trackingCode").GetString()!, equipment.Code })
        {
            var tracking = await Json(await Track(api, HttpMethod.Get, code));
            Assert.Equal(JsonValueKind.Null, tracking.GetProperty("pickup").ValueKind);
            Assert.Equal(JsonValueKind.Null, tracking.GetProperty("transferAccounts").ValueKind);
            Assert.NotEqual(JsonValueKind.Null, tracking.GetProperty("appointment").ValueKind);
            Assert.Equal("Calle Duarte 12, Los Mameyes", tracking.GetProperty("address").GetString());
        }
    }

    // ---- cancelación del cliente (6 horas) ----

    [Fact]
    public async Task TIE_07_the_customer_cancels_up_to_6_hours_before_the_pickup_and_the_stock_and_the_hour_come_back_once()
    {
        var (api, phone, point, order) = await Ordered(stock: 5, quantity: 2);
        using var _api = api;
        Assert.Equal(3, await StockOf(api, phone));
        SetNow(api, PickupUtc.AddHours(-6)); // exactamente 6 horas antes

        var response = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tracking = await Json(response);
        Assert.Equal(("Cancelled", false), (tracking.GetProperty("status").GetString(), tracking.GetProperty("canCancel").GetBoolean()));
        Assert.Equal(5, await StockOf(api, phone));
        Assert.Equal(PickupBookingStatus.Released, Assert.Single(await BookingsOf(api)).Status);
        var stored = await OrderOf(api, order.Id);
        Assert.Equal((OrderStatus.Cancelled, true, (DateTime?)PickupUtc.AddHours(-6)), (stored.Status, stored.StockRestored, stored.ClosedAtUtc));

        var again = await Track(api, HttpMethod.Delete, order.Code, "/appointment");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(again));
        Assert.Equal(5, await StockOf(api, phone)); // no se devuelve dos veces
        Assert.Contains("10:00", await HourSlotsOf(api, point));
    }

    private static async Task<string[]> HourSlotsOf(OrdersApi api, Guid point)
    {
        var hours = await Json(await api.Client.GetAsync($"/v1/pickup-points/{point}/hours"));
        return hours.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Tomorrow.ToString("yyyy-MM-dd"))
            .GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("start").GetString()!).ToArray();
    }

    [Fact]
    public async Task TIE_07_with_less_than_6_hours_left_the_customer_cannot_cancel_and_is_sent_to_whatsapp()
    {
        var (api, phone, _, order) = await Ordered(stock: 5, quantity: 2);
        using var _api = api;
        SetNow(api, PickupUtc.AddHours(-6).AddSeconds(1)); // 5 h 59 min 59 s

        var tracking = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.False(tracking.GetProperty("canCancel").GetBoolean());
        var response = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("CANCELACION_FUERA_DE_PLAZO", await Code(response));
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status);
        Assert.Equal(3, await StockOf(api, phone));
        Assert.Equal(PickupBookingStatus.Confirmed, Assert.Single(await BookingsOf(api)).Status);
    }

    [Fact]
    public async Task TIE_07_two_stale_copies_of_the_same_order_cancelled_one_after_the_other_give_the_stock_back_only_once()
    {
        var (api, phone, _, order) = await Ordered(stock: 5, quantity: 2);
        using var _api = api;
        using var firstScope = api.Factory.Services.CreateScope();
        using var secondScope = api.Factory.Services.CreateScope();
        var first = firstScope.ServiceProvider.GetRequiredService<Flt.Application.Orders.IOrderStore>();
        var second = secondScope.ServiceProvider.GetRequiredService<Flt.Application.Orders.IOrderStore>();
        var copyA = (await first.FindOrderForUpdateAsync(order.Id, CancellationToken.None))!; // las dos leen la orden Pendiente antes de que alguna guarde
        var copyB = (await second.FindOrderForUpdateAsync(order.Id, CancellationToken.None))!;
        copyA.Cancel(PickupUtc);
        copyB.Cancel(PickupUtc);

        var firstWon = await first.SaveCancelledStoreOrderAsync(copyA, CancellationToken.None);
        var secondWon = await second.SaveCancelledStoreOrderAsync(copyB, CancellationToken.None);

        Assert.Equal((true, false), (firstWon, secondWon)); // solo quien devolvió la existencia avisaría al cliente
        Assert.Equal(5, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_07_a_tracking_code_that_does_not_exist_cannot_cancel_anything()
    {
        var (api, phone, _, _) = await Ordered();
        using var _api = api;

        var response = await Track(api, HttpMethod.Delete, "codigo-que-no-existe", "/appointment");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(3, await StockOf(api, phone));
    }

    // ---- cancelación del panel ----

    [Theory]
    [InlineData("Salesperson")]
    [InlineData("Administrator")]
    public async Task TIE_07_the_salesperson_or_the_administrator_cancels_a_pending_store_order_giving_back_the_stock_and_the_hour(string role)
    {
        var (api, phone, point, order) = await Ordered(stock: 5, quantity: 2);
        using var _api = api;
        SetNow(api, PickupUtc.AddHours(-1)); // el panel cancela aunque falte menos de 6 horas

        var response = await Panel(api, HttpMethod.Post, $"/{order.Id}/cancel", new { reason = "El cliente avisó por teléfono" }, role);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        Assert.Equal(("Cancelled", "Store"), (detail.GetProperty("status").GetString(), detail.GetProperty("type").GetString()));
        Assert.Equal(5, await StockOf(api, phone));
        Assert.Equal(PickupBookingStatus.Released, Assert.Single(await BookingsOf(api)).Status);
        Assert.Contains("10:00", await HourSlotsOf(api, point)); // la hora de mañana sigue siendo futura
        var entry = Assert.Single(await Query(api, db => db.AuditEntries.Where(a => a.EntityType == "Order" && a.Action == "Cancelled").ToListAsync()));
        Assert.Equal(("Pending", "El cliente avisó por teléfono"), (entry.OldValue, entry.NewValue));

        var again = await Panel(api, HttpMethod.Post, $"/{order.Id}/cancel", new { }, role);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("ESTADO_INVALIDO", await Code(again));
        Assert.Equal(5, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_07_the_panel_cancellation_needs_a_store_order_a_short_reason_and_a_session()
    {
        var (api, phone, _, order) = await Ordered();
        using var _api = api;
        var repair = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));

        var tooLong = await Panel(api, HttpMethod.Post, $"/{order.Id}/cancel", new { reason = new string('x', 301) }, "Salesperson");
        var notStore = await Panel(api, HttpMethod.Post, $"/{repair.GetProperty("id").GetGuid()}/cancel", new { }, "Administrator");
        var unknown = await Panel(api, HttpMethod.Post, $"/{Guid.NewGuid()}/cancel", new { }, "Administrator");
        var anonymous = await api.Client.PostAsJsonAsync($"/v1/panel/orders/{order.Id}/cancel", new { });

        Assert.Equal((HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA"), (tooLong.StatusCode, await Code(tooLong)));
        Assert.Equal(["reason"], await Fields(tooLong));
        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (notStore.StatusCode, await Code(notStore)));
        Assert.Equal((HttpStatusCode.NotFound, "ORDEN_NO_ENCONTRADA"), (unknown.StatusCode, await Code(unknown)));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal((OrderStatus.Pending, 3), ((await OrderOf(api, order.Id)).Status, await StockOf(api, phone)));
    }

    // ---- cambio de hora (TIE-07) ----

    [Fact]
    public async Task TIE_07_the_salesperson_changes_the_hour_the_old_one_is_freed_the_new_one_taken_and_the_48_hours_restart()
    {
        var (api, phone, point, order) = await Ordered(capacity: 1);
        using var _api = api;

        var response = await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", new { pickupPointId = point, date = "2026-03-11", start = "13:00" }, "Salesperson");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await Json(response);
        var pickup = detail.GetProperty("pickup");
        Assert.Equal(("2026-03-11", "13:00", "14:00"), (pickup.GetProperty("date").GetString(), pickup.GetProperty("start").GetString(), pickup.GetProperty("end").GetString()));
        var newPickup = new DateTime(2026, 3, 11, 17, 0, 0, DateTimeKind.Utc);
        Assert.Equal(newPickup.AddHours(48), pickup.GetProperty("releaseAt").GetDateTime().ToUniversalTime());
        var bookings = (await BookingsOf(api)).OrderBy(b => b.StartUtc).ToArray();
        Assert.Equal([(PickupUtc, PickupBookingStatus.Released), (newPickup, PickupBookingStatus.Confirmed)], bookings.Select(b => (b.StartUtc, b.Status)));
        Assert.Equal((newPickup, point), ((await OrderOf(api, order.Id)).PickupAtUtc!.Value, (await OrderOf(api, order.Id)).PickupPointId!.Value));
        Assert.Equal(3, await StockOf(api, phone)); // cambiar la hora no toca la existencia
        Assert.Contains("10:00", await HourSlotsOf(api, point)); // la hora vieja quedó libre
        Assert.DoesNotContain("13:00", await HourSlotsOf(api, point)); // el cupo es de 1
        var tracking = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal("13:00", tracking.GetProperty("pickup").GetProperty("start").GetString());
    }

    [Fact]
    public async Task TIE_07_the_same_hour_can_be_confirmed_again_and_a_change_to_another_point_moves_the_booking()
    {
        var (api, _, point, order) = await Ordered(capacity: 1);
        using var _api = api;
        var other = await NewPoint(api, capacity: 1, name: "Punto Sur");

        var same = await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", new { pickupPointId = point, date = "2026-03-11", start = "10:00" }, "Administrator"); // su propio cupo no cuenta
        var moved = await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", new { pickupPointId = other, date = "2026-03-11", start = "10:00" }, "Salesperson");

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal("Punto Sur", (await Json(moved)).GetProperty("pickup").GetProperty("pointName").GetString());
        Assert.Equal(other, (await OrderOf(api, order.Id)).PickupPointId);
        var open = (await BookingsOf(api)).Where(b => b.Status == PickupBookingStatus.Confirmed).ToArray();
        Assert.Equal(other, Assert.Single(open).PickupPointId);
        Assert.Contains("10:00", await HourSlotsOf(api, point));
    }

    [Fact]
    public async Task TIE_07_changing_to_an_hour_without_room_or_not_offered_is_rejected_and_keeps_the_current_one()
    {
        var (api, phone, point, order) = await Ordered(stock: 10, capacity: 1);
        using var _api = api;
        await PlaceStore(api, point, [Item(phone)], "12:00", b => b["email"] = "otro@correo.com");
        var inactive = await NewPoint(api, active: false);
        var cases = new (object Body, HttpStatusCode Status, string Code)[]
        {
            (new { pickupPointId = point, date = "2026-03-11", start = "12:00" }, HttpStatusCode.Conflict, "HORA_NO_DISPONIBLE"),   // sin cupo
            (new { pickupPointId = point, date = "2026-03-11", start = "18:00" }, HttpStatusCode.Conflict, "HORA_NO_DISPONIBLE"),   // fuera de las horas
            (new { pickupPointId = point, date = "2026-03-10", start = "09:00" }, HttpStatusCode.Conflict, "HORA_NO_DISPONIBLE"),   // ya pasó
            (new { pickupPointId = inactive, date = "2026-03-11", start = "10:00" }, HttpStatusCode.NotFound, "PUNTO_NO_ENCONTRADO"),
            (new { pickupPointId = Guid.NewGuid(), date = "2026-03-11", start = "10:00" }, HttpStatusCode.NotFound, "PUNTO_NO_ENCONTRADO"),
            (new { pickupPointId = point, date = "2026-03-11", start = "10:30" }, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA"),
            (new { pickupPointId = (Guid?)null, date = "2026-03-11", start = "10:00" }, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA"),
        };

        foreach (var (body, status, code) in cases)
        {
            var response = await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", body, "Salesperson");
            Assert.Equal((status, code), (response.StatusCode, await Code(response)));
        }

        var stored = await OrderOf(api, order.Id);
        Assert.Equal((point, PickupUtc), (stored.PickupPointId!.Value, stored.PickupAtUtc!.Value));
        var mine = await BookingsOf(api, order.Id);
        Assert.Equal(PickupBookingStatus.Confirmed, Assert.Single(mine).Status); // la reserva vieja sigue ahí: nada se liberó
    }

    [Fact]
    public async Task TIE_07_the_hour_of_a_cancelled_or_other_type_of_order_cannot_be_changed()
    {
        var (api, _, point, order) = await Ordered();
        using var _api = api;
        var repair = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));
        var body = new { pickupPointId = point, date = "2026-03-11", start = "13:00" };
        await Panel(api, HttpMethod.Post, $"/{order.Id}/cancel", new { }, "Salesperson");

        var cancelled = await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", body, "Salesperson");
        var notStore = await Panel(api, HttpMethod.Put, $"/{repair.GetProperty("id").GetGuid()}/pickup", body, "Administrator");

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (cancelled.StatusCode, await Code(cancelled)));
        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (notStore.StatusCode, await Code(notStore)));
        Assert.Equal(PickupUtc, (await OrderOf(api, order.Id)).PickupAtUtc);
    }

    // ---- liberación a las 48 horas (TIE-07) ----

    [Fact]
    public async Task TIE_07_at_47_hours_59_minutes_59_seconds_nothing_is_released_and_at_48_hours_the_order_is_cancelled()
    {
        var (api, phone, point, order) = await Ordered(stock: 5, quantity: 2);
        using var _api = api;

        SetNow(api, PickupUtc.AddHours(48).AddSeconds(-1));
        Assert.Equal(0, await RunRelease(api));
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status);
        Assert.Equal(3, await StockOf(api, phone));
        Assert.Empty(await EmailRecipients(api, EmailTemplate.StoreOrderReleased));

        SetNow(api, PickupUtc.AddHours(48));
        Assert.Equal(1, await RunRelease(api));

        var stored = await OrderOf(api, order.Id);
        Assert.Equal((OrderStatus.Cancelled, true, (DateTime?)PickupUtc.AddHours(48)), (stored.Status, stored.StockRestored, stored.ClosedAtUtc));
        Assert.Equal(5, await StockOf(api, phone));
        Assert.Equal(PickupBookingStatus.Released, Assert.Single(await BookingsOf(api)).Status);
        Assert.Equal(["ana@correo.com"], await EmailRecipients(api, EmailTemplate.StoreOrderReleased));
        var email = Assert.Single(await Query(api, db => db.OutgoingEmails.Where(e => e.Template == EmailTemplate.StoreOrderReleased).ToListAsync()));
        Assert.Equal((EmailReferenceType.Order, order.Id), (email.ReferenceType, email.ReferenceId));
        _ = point;
    }

    [Fact]
    public async Task TIE_07_the_release_email_has_its_own_text_with_the_order_the_products_and_the_hour()
    {
        var (api, _, _, order) = await Ordered(quantity: 2);
        using var _api = api;
        SetNow(api, PickupUtc.AddHours(48));
        await RunRelease(api);
        var queued = await Query(api, db => db.OutgoingEmails.SingleAsync(e => e.Template == EmailTemplate.StoreOrderReleased));
        using var scope = api.Factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetServices<IEmailModelProvider>().Single(p => p.Template == EmailTemplate.StoreOrderReleased);

        var mail = await new BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).RenderAsync(await provider.BuildAsync(queued));

        Assert.Equal("Liberamos tu orden", mail.Subject);
        foreach (var text in new[] { "Hola, Ana.", "no la recogiste dentro de las 48 horas", "Orden: 0001", "Productos: 2 × Teléfono de prueba", "Hora de recogida: Miércoles 11, 10:00 a. m.", "Punto: Punto Norte, Calle Ficticia 123" })
            Assert.Contains(text, mail.Text);
        Assert.Contains("Liberamos tu orden", mail.Html);
        Assert.Contains("Teléfono de prueba", mail.Html);
        _ = order;
    }

    [Fact]
    public async Task TIE_07_repeating_the_task_releases_nothing_twice_and_sends_one_email_and_gives_back_the_stock_once()
    {
        var (api, phone, _, order) = await Ordered(stock: 5, quantity: 2);
        using var _api = api;
        SetNow(api, PickupUtc.AddHours(72));

        var counts = new[] { await RunRelease(api), await RunRelease(api), await RunRelease(api) };

        Assert.Equal([1, 0, 0], counts);
        Assert.Equal(5, await StockOf(api, phone));
        Assert.Single(await EmailRecipients(api, EmailTemplate.StoreOrderReleased));
        Assert.Equal(OrderStatus.Cancelled, (await OrderOf(api, order.Id)).Status);
    }

    [Fact]
    public async Task TIE_07_an_order_already_cancelled_or_delivered_is_not_touched_by_the_release()
    {
        var (api, phone, point, cancelled) = await Ordered(stock: 10, quantity: 2);
        using var _api = api;
        var delivered = await PlaceStore(api, point, [Item(phone, 3)], "11:00", b => b["email"] = "dos@correo.com");
        await Track(api, HttpMethod.Delete, cancelled.Code, "/appointment"); // el cliente la canceló a tiempo
        Assert.Equal(7, await StockOf(api, phone));
        await Query(api, db => db.Orders.Where(o => o.Id == delivered.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrderStatus.Closed))); // entregada (026)
        SetNow(api, PickupUtc.AddDays(10));

        var released = await RunRelease(api);

        Assert.Equal(0, released);
        Assert.Equal(7, await StockOf(api, phone)); // ni se devuelve de nuevo lo cancelado ni lo entregado
        Assert.Equal((OrderStatus.Cancelled, OrderStatus.Closed), ((await OrderOf(api, cancelled.Id)).Status, (await OrderOf(api, delivered.Id)).Status));
        Assert.Empty(await EmailRecipients(api, EmailTemplate.StoreOrderReleased));
    }

    [Fact]
    public async Task TIE_07_the_release_is_only_for_store_orders_repairs_and_equipment_purchases_are_not_touched()
    {
        var (api, _, _, order) = await Ordered();
        using var _api = api;
        var repair = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));
        var intercom = await NewProduct(api);
        var equipment = await PlaceOrder(api, [Item(intercom)], "11:00", b => b["email"] = "equipo@correo.com");
        SetNow(api, PickupUtc.AddDays(30));

        Assert.Equal(1, await RunRelease(api));

        Assert.Equal(OrderStatus.Cancelled, (await OrderOf(api, order.Id)).Status);
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, repair.GetProperty("id").GetGuid())).Status);
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, equipment.Id)).Status);
        Assert.Equal(4, await StockOf(api, intercom));
    }

    [Fact]
    public async Task TIE_07_the_release_frees_the_capacity_for_another_customer_and_gives_back_every_line()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, "Teléfono de prueba", stock: 4);
        var cable = await NewElectronic(api, "Cable de prueba", 250m, stock: 6);
        var point = await NewPoint(api, capacity: 1);
        var order = await PlaceStore(api, point, [Item(phone, 4), Item(cable, 6)], "10:00");
        Assert.Equal((0, 0), (await StockOf(api, phone), await StockOf(api, cable)));
        SetNow(api, PickupUtc.AddHours(49));

        await RunRelease(api);

        Assert.Equal((4, 6), (await StockOf(api, phone), await StockOf(api, cable)));
        Assert.Equal(PickupBookingStatus.Released, Assert.Single(await BookingsOf(api, order.Id)).Status);
        Assert.Equal(OrderStatus.Cancelled, (await OrderOf(api, order.Id)).Status);
    }

    [Fact]
    public async Task TIE_07_changing_the_hour_restarts_the_term_the_old_deadline_no_longer_applies()
    {
        var (api, phone, point, order) = await Ordered(stock: 5, quantity: 2);
        using var _api = api;
        await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", new { pickupPointId = point, date = "2026-03-11", start = "16:00" }, "Salesperson"); // 20:00 UTC
        var newPickup = new DateTime(2026, 3, 11, 20, 0, 0, DateTimeKind.Utc);

        SetNow(api, PickupUtc.AddHours(48)); // el plazo viejo
        Assert.Equal(0, await RunRelease(api));
        SetNow(api, newPickup.AddHours(48).AddSeconds(-1));
        Assert.Equal(0, await RunRelease(api));
        Assert.Equal(OrderStatus.Pending, (await OrderOf(api, order.Id)).Status);
        Assert.Equal(3, await StockOf(api, phone));

        SetNow(api, newPickup.AddHours(48));
        Assert.Equal(1, await RunRelease(api));
        Assert.Equal(5, await StockOf(api, phone));
        Assert.Equal(PickupBookingStatus.Released, Assert.Single(await BookingsOf(api), b => b.StartUtc == newPickup).Status);
    }

    [Fact]
    public async Task TIE_07_once_the_48_hours_have_passed_the_salesperson_cannot_save_the_order_with_a_new_hour_even_if_the_task_has_not_run_yet()
    {
        var (api, phone, point, order) = await Ordered();
        using var _api = api;
        var publish = await AsSalesperson(api, HttpMethod.Put, $"/v1/panel/pickup-points/{point}/availability",
            new { date = "2026-03-14", blocks = new[] { new { start = "08:00", end = "17:00" } } });
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        SetNow(api, PickupUtc.AddHours(48)); // el plazo llegó y la tarea aún no corrió

        var response = await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", new { pickupPointId = point, date = "2026-03-14", start = "10:00" }, "Salesperson");

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        Assert.Equal(PickupUtc, (await OrderOf(api, order.Id)).PickupAtUtc);
        Assert.Equal(1, await RunRelease(api)); // la tarea la libera con su hora de siempre
        Assert.Equal(5, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_07_a_released_order_cannot_be_given_a_new_hour_by_the_salesperson()
    {
        var (api, _, point, order) = await Ordered();
        using var _api = api;
        SetNow(api, PickupUtc.AddHours(48));
        await RunRelease(api);
        SetNow(api, PickupUtc.AddHours(40)); // aunque el reloj vuelva atrás, la orden ya no está pendiente

        var response = await Panel(api, HttpMethod.Put, $"/{order.Id}/pickup", new { pickupPointId = point, date = "2026-03-11", start = "13:00" }, "Salesperson");

        Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
    }
}

