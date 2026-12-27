using System.Net;
using System.Text.Json;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Domain.Orders;
using Flt.Domain.Pickup;
using Flt.Emails;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Orders;

/// <summary>TIE-02 y TIE-05: ordenar electrónicos que se recogen en un punto (POST /v1/orders/store) y las cuentas para transferir (GET /v1/bank-accounts).</summary>
public class StoreOrderTests : StoreTestBase
{
    // ---- la orden ----

    [Fact]
    public async Task TIE_02_a_cash_order_is_born_pending_with_the_pickup_confirmed_the_stock_reserved_and_no_address()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, "Teléfono de prueba", 18500m, stock: 5);
        var cable = await NewElectronic(api, "Cable de prueba", 250m, stock: 10);
        var point = await NewPoint(api, name: "Punto Norte");

        var response = await PostStore(api.Client, StoreBody(point, [Item(phone, 2), Item(cable, 3)]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(("0001", "Pending", "Cash", 37750m), (body.GetProperty("number").GetString(), body.GetProperty("status").GetString(), body.GetProperty("paymentMethod").GetString(), body.GetProperty("total").GetDecimal()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("transferAccounts").ValueKind);
        var pickup = body.GetProperty("pickup");
        Assert.Equal(("Punto Norte", "Calle Ficticia 123, Santo Domingo Este", "2026-03-11", "10:00", "11:00"),
            (pickup.GetProperty("pointName").GetString(), pickup.GetProperty("pointAddress").GetString(), pickup.GetProperty("date").GetString(), pickup.GetProperty("start").GetString(), pickup.GetProperty("end").GetString()));
        Assert.Equal(PickupUtc.AddHours(48), body.GetProperty("releaseAt").GetDateTime().ToUniversalTime());
        var lines = body.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(["Cable de prueba", "Teléfono de prueba"], lines.Select(l => l.GetProperty("name").GetString()));
        Assert.Equal((250m, 750m), (lines[0].GetProperty("unitPrice").GetDecimal(), lines[0].GetProperty("subtotal").GetDecimal()));

        var id = body.GetProperty("id").GetGuid();
        var order = await OrderOf(api, id);
        Assert.Equal((OrderType.Store, OrderStatus.Pending, OrderChannel.Web, point, PickupUtc, "1"), (order.Type, order.Status, order.Channel, order.PickupPointId, order.PickupAtUtc, order.TermsVersion));
        Assert.Equal(("", "", 0d, 0d, null, null), (order.Address, order.City, order.Latitude, order.Longitude, order.DistanceKm, order.DistanceFee));
        var booking = Assert.Single(await BookingsOf(api));
        Assert.Equal((PickupBookingStatus.Confirmed, id, point, PickupUtc), (booking.Status, booking.OrderId, booking.PickupPointId, booking.StartUtc));
        Assert.Equal((3, 7), (await StockOf(api, phone), await StockOf(api, cable)));
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync()));
    }

    [Fact]
    public async Task TIE_02_the_client_cannot_set_prices_or_totals_the_server_uses_the_price_of_the_moment()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, price: 18500m);
        var point = await NewPoint(api);
        var body = StoreBody(point, [new { productId = phone, quantity = 1, unitPrice = 1m, price = 1m, subtotal = 1m }], change: b => { b["total"] = 1m; b["unitPrice"] = 1m; b["status"] = "Closed"; });

        var response = await PostStore(api.Client, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await Json(response);
        Assert.Equal((18500m, "Pending"), (created.GetProperty("total").GetDecimal(), created.GetProperty("status").GetString()));
        var line = Assert.Single(await Query(api, db => db.OrderLines.ToListAsync()));
        Assert.Equal(18500m, line.UnitPrice);
    }

    [Fact]
    public async Task TIE_02_the_price_is_frozen_when_ordering_a_later_change_does_not_change_the_order()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, price: 18500m);
        var point = await NewPoint(api);
        var placed = await PlaceStore(api, point, [Item(phone)]);
        var update = await AsAdministrator(api, HttpMethod.Put, $"/v1/panel/products/{phone}", new Dictionary<string, object?>
        {
            ["area"] = "Electronics", ["name"] = "Teléfono de prueba", ["model"] = "M-1", ["price"] = 25000m, ["stock"] = 4, ["installMinutes"] = 0, ["usage"] = "New", ["isActive"] = true,
            ["propertyTypes"] = Array.Empty<string>(), ["photoIds"] = Array.Empty<Guid>(),
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var tracking = await Json(await Track(api, HttpMethod.Get, placed.Code));

        Assert.Equal(18500m, tracking.GetProperty("total").GetDecimal());
        Assert.Equal(18500m, tracking.GetProperty("lines")[0].GetProperty("unitPrice").GetDecimal());
    }

    [Fact]
    public async Task BOT_09_TIE_02_a_chatbot_header_does_not_change_the_channel_and_the_same_email_is_the_same_customer()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);

        await PostStore(api.Client, StoreBody(point, [Item(phone)], "09:00"), forgedChatbotHeader: "bot-1");
        await PostStore(api.Client, StoreBody(point, [Item(phone)], "11:00", b => b["name"] = "Ana María Pérez"));

        var orders = await Query(api, db => db.Orders.AsNoTracking().OrderBy(o => o.Number).ToListAsync());
        Assert.Equal([OrderChannel.Web, OrderChannel.Web], orders.Select(o => o.Channel));
        Assert.Equal(1, await Query(api, db => db.Customers.CountAsync()));
        Assert.Equal("Ana María Pérez", (await Query(api, db => db.Customers.SingleAsync())).Name);
    }

    [Fact]
    public async Task TIE_02_the_emails_say_where_and_when_to_pick_up_and_go_to_the_salespeople_not_the_technicians()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, "Teléfono de prueba", 18500m);
        var point = await NewPoint(api, name: "Punto Norte");
        await PostStore(api.Client, StoreBody(point, [Item(phone, 2)], change: b => { b["name"] = "Ana <b>Pérez</b>"; b["paymentMethod"] = "Cash"; }));

        var queued = await Query(api, db => db.OutgoingEmails.ToListAsync());

        Assert.Equal(2, queued.Count);
        Assert.Equal(["ana@correo.com"], await EmailRecipients(api, EmailTemplate.OrderReceived));
        Assert.Equal([ApiFactory.SalespersonEmail], await EmailRecipients(api, EmailTemplate.NewOrder)); // ni el técnico ni el que está inactivo
        using var scope = api.Factory.Services.CreateScope();
        var renderer = new BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var providers = scope.ServiceProvider.GetServices<IEmailModelProvider>().ToDictionary(p => p.Template);

        var customerMail = await renderer.RenderAsync(await providers[EmailTemplate.OrderReceived].BuildAsync(queued.Single(e => e.Template == EmailTemplate.OrderReceived)));
        var salespersonMail = await renderer.RenderAsync(await providers[EmailTemplate.NewOrder].BuildAsync(queued.Single(e => e.Template == EmailTemplate.NewOrder)));

        Assert.Equal("Recibimos tu orden", customerMail.Subject);
        foreach (var text in new[] { "0001", "Compra de electrónicos", "Para recoger: Miércoles 11, 10:00 a. m.", "Punto: Punto Norte, Calle Ficticia 123", "Efectivo al recoger", "Total de tu compra: RD$37,000", "hasta 6 horas antes", "48 horas" })
            Assert.Contains(text, customerMail.Text);
        Assert.DoesNotContain("Dirección:", customerMail.Text);
        Assert.DoesNotContain("Pagas después de recibir la visita", customerMail.Text);
        Assert.DoesNotContain("<b>", customerMail.Html);
        Assert.Equal("Nueva orden 0001", salespersonMail.Subject);
        foreach (var text in new[] { "Equipos: 2 × Teléfono de prueba", "Recoge: Miércoles 11, 10:00 a. m.", "Punto Norte", "Total: RD$37,000" })
            Assert.Contains(text, salespersonMail.Text);
        Assert.DoesNotContain("Síntomas", salespersonMail.Text);
        Assert.DoesNotContain("Dirección:", salespersonMail.Text);
    }

    [Fact]
    public async Task TIE_02_the_usage_limit_of_the_orders_applies()
    {
        using var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "2");
        var phone = await NewElectronic(api, stock: 20);
        var point = await NewPoint(api, capacity: 5);
        await PostStore(api.Client, StoreBody(point, [Item(phone)], "09:00"));
        await PostStore(api.Client, StoreBody(point, [Item(phone)], "10:00"));

        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostStore(api.Client, StoreBody(point, [Item(phone)], "11:00"))).StatusCode);
        Assert.Equal(2, (await StoreCounts(api)).Orders);
    }

    // ---- validaciones ----

    [Fact]
    public async Task TIE_02_every_wrong_field_is_named_in_data_fields_and_nothing_is_created()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);
        (string[] Fields, Action<Dictionary<string, object?>> Change)[] cases =
        [
            (["name"], b => b["name"] = "  "),
            (["phone"], b => b["phone"] = "123"),
            (["email"], b => b["email"] = "ana"),
            (["paymentMethod"], b => b["paymentMethod"] = null),
            (["paymentMethod"], b => b["paymentMethod"] = "Card"),
            (["acceptedTerms"], b => b["acceptedTerms"] = false),
            (["pickupPointId"], b => b["pickupPointId"] = null),
            (["date"], b => b["date"] = "11/03/2026"),
            (["start"], b => b["start"] = "10:30"),
            (["date", "start"], b => { b["date"] = null; b["start"] = null; }),
            (["items"], b => b["items"] = Array.Empty<object>()),
            (["items"], b => b["items"] = null),
            (["name", "phone", "acceptedTerms", "pickupPointId", "items"], b => { b["name"] = ""; b["phone"] = ""; b["email"] = ""; b["acceptedTerms"] = false; b["pickupPointId"] = null; b["items"] = null; }),
        ];

        foreach (var (fields, change) in cases)
        {
            var response = await PostStore(api.Client, StoreBody(point, [Item(phone)], change: change));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
            Assert.Equal(fields, await Fields(response));
        }

        Assert.Equal((0, 0, 0), await StoreCounts(api));
        Assert.Equal(5, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_02_an_intercom_equipment_a_spare_part_an_inactive_or_unknown_product_is_rejected_and_names_items()
    {
        using var api = await CreateStore();
        var intercom = await NewProduct(api, "Videoportero Kocom", 6500m, 5);
        var sparePart = await NewProduct(api, "Fuente 12V", 450m, 5, 30, true, "Intercom", "SparePart");
        var inactive = await NewElectronic(api, "Teléfono retirado", active: false);
        var good = await NewElectronic(api);
        var point = await NewPoint(api);

        foreach (var productId in new[] { intercom, sparePart, inactive, Guid.NewGuid() })
        {
            var alone = await PostStore(api.Client, StoreBody(point, [Item(productId)]));
            var mixed = await PostStore(api.Client, StoreBody(point, [Item(good), Item(productId)]));

            foreach (var response in new[] { alone, mixed })
            {
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
                Assert.Equal(["items"], await Fields(response));
            }
        }

        Assert.Equal((0, 0, 0), await StoreCounts(api));
        Assert.Equal((5, 5), (await StockOf(api, good), await StockOf(api, intercom)));
    }

    [Fact]
    public async Task TIE_02_each_product_takes_from_1_to_10_units_and_the_same_product_twice_is_summed()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, stock: 50);
        var point = await NewPoint(api, capacity: 5);

        foreach (var items in new[] { new[] { Item(phone, 0) }, new[] { Item(phone, 11) }, new[] { Item(phone, -1) }, new[] { Item(phone, 6), Item(phone, 6) } })
        {
            var response = await PostStore(api.Client, StoreBody(point, items));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["items"], await Fields(response));
        }

        var ok = await PostStore(api.Client, StoreBody(point, [Item(phone, 4), Item(phone, 6)]));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal(40, await StockOf(api, phone));
        Assert.Equal(10, (await Query(api, db => db.OrderLines.SingleAsync())).Quantity);
    }

    [Fact]
    public async Task TIE_02_an_inactive_or_unknown_point_is_not_found_and_creates_nothing()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api);
        var inactive = await NewPoint(api, active: false);

        foreach (var point in new[] { inactive, Guid.NewGuid() })
        {
            var response = await PostStore(api.Client, StoreBody(point, [Item(phone)]));

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("PUNTO_NO_ENCONTRADO", await Code(response));
        }

        Assert.Equal((0, 0, 0), await StoreCounts(api));
        Assert.Equal(5, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_01_an_hour_that_is_not_offered_is_a_conflict_and_creates_nothing()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);
        (string Date, string Start)[] notOffered =
        [
            (Tomorrow.ToString("yyyy-MM-dd"), "17:00"),                  // fuera del bloque
            (Tomorrow.ToString("yyyy-MM-dd"), "07:00"),                  // antes del bloque
            (Today.ToString("yyyy-MM-dd"), "09:00"),                     // hoy, ya pasó (son las 11:00)
            (Tomorrow.AddDays(1).ToString("yyyy-MM-dd"), "10:00"),       // un día sin horas publicadas
            (Today.AddDays(20).ToString("yyyy-MM-dd"), "10:00"),         // más allá de 14 días
        ];

        foreach (var (date, start) in notOffered)
        {
            var response = await PostStore(api.Client, StoreBody(point, [Item(phone)], start, b => b["date"] = date));

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("HORA_NO_DISPONIBLE", await Code(response));
        }

        Assert.Equal((0, 0, 0), await StoreCounts(api));
        Assert.Equal(5, await StockOf(api, phone));
    }

    // ---- cupo de recogida (TIE-01 + 025) ----

    [Fact]
    public async Task TIE_01_the_last_spot_of_an_hour_goes_to_one_customer_and_a_cancellation_frees_it_again()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, stock: 10);
        var point = await NewPoint(api, capacity: 1);
        var first = await PlaceStore(api, point, [Item(phone)], "10:00", b => b["email"] = "uno@correo.com");

        var second = await PostStore(api.Client, StoreBody(point, [Item(phone)], "10:00", b => b["email"] = "dos@correo.com"));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("HORA_NO_DISPONIBLE", await Code(second));
        Assert.Equal((1, 1, 1), await StoreCounts(api));
        Assert.Equal(9, await StockOf(api, phone)); // quien se quedó sin hora no se llevó la existencia
        Assert.DoesNotContain("10:00", await HourSlots(api, point));
        Assert.Equal(HttpStatusCode.Created, (await PostStore(api.Client, StoreBody(point, [Item(phone)], "11:00", b => b["email"] = "dos@correo.com"))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Track(api, HttpMethod.Delete, first.Code, "/appointment")).StatusCode);
        Assert.Contains("10:00", await HourSlots(api, point));
        Assert.Equal(HttpStatusCode.Created, (await PostStore(api.Client, StoreBody(point, [Item(phone)], "10:00", b => b["email"] = "tres@correo.com"))).StatusCode);
    }

    private static async Task<string[]> HourSlots(OrdersApi api, Guid point)
    {
        var hours = await Json(await api.Client.GetAsync($"/v1/pickup-points/{point}/hours"));
        return hours.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Tomorrow.ToString("yyyy-MM-dd"))
            .GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("start").GetString()!).ToArray();
    }

    [Fact]
    public async Task TIE_01_an_hour_that_is_full_is_no_longer_offered_to_the_customer()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, stock: 10);
        var point = await NewPoint(api, capacity: 1);
        Assert.Contains("10:00", await HourSlots(api, point));

        await PlaceStore(api, point, [Item(phone)], "10:00");

        Assert.DoesNotContain("10:00", await HourSlots(api, point));
        Assert.Contains("11:00", await HourSlots(api, point));
    }

    // ---- existencia (TIE-05) ----

    [Fact]
    public async Task TIE_05_more_units_than_the_stock_is_a_conflict_that_says_how_many_are_left_and_creates_nothing()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, "Teléfono de prueba", stock: 2);
        var point = await NewPoint(api);

        var response = await PostStore(api.Client, StoreBody(point, [Item(phone, 3)]));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(response));
        var shortage = Assert.Single(await Lines(response));
        Assert.Equal((phone, "Teléfono de prueba", 2), (shortage.GetProperty("productId").GetGuid(), shortage.GetProperty("name").GetString(), shortage.GetProperty("available").GetInt32()));
        Assert.Contains("quedan 2", (await Json(response)).GetProperty("message").GetString());
        Assert.Equal((0, 0, 0), await StoreCounts(api));
        Assert.Equal(2, await StockOf(api, phone));
    }

    [Fact]
    public async Task TIE_05_the_last_unit_is_sold_once_the_second_customer_gets_a_sold_out_notice_and_the_hour_is_not_taken()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, "Teléfono de prueba", stock: 1);
        var point = await NewPoint(api, capacity: 1);

        var first = await PostStore(api.Client, StoreBody(point, [Item(phone)], "10:00", b => b["email"] = "uno@correo.com"));
        var second = await PostStore(api.Client, StoreBody(point, [Item(phone)], "11:00", b => b["email"] = "dos@correo.com"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(second));
        var shortage = Assert.Single(await Lines(second));
        Assert.Equal(0, shortage.GetProperty("available").GetInt32());
        Assert.Contains("agotado", (await Json(second)).GetProperty("message").GetString());
        Assert.Equal(0, await StockOf(api, phone));
        Assert.Equal((1, 1, 1), await StoreCounts(api));
        Assert.Contains("11:00", await HourSlots(api, point)); // la hora de quien perdió sigue libre
    }

    [Fact]
    public async Task TIE_05_a_unit_taken_between_the_check_and_the_deduction_still_gives_the_sold_out_notice_and_rolls_everything_back()
    {
        using var api = await CreateStore();
        var phone = await NewElectronic(api, stock: 1);
        var cable = await NewElectronic(api, "Cable de prueba", 250m, stock: 5);
        var point = await NewPoint(api);
        await Query(api, async db =>
        {
            // Otra orden se lleva lo que queda del otro producto justo después de descontar el primero: la revisión previa ya había visto existencia.
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER TakeTheOther AFTER UPDATE OF Stock ON Products BEGIN UPDATE Products SET Stock = 0 WHERE Id <> NEW.Id AND Name IN ('Cable de prueba', 'Teléfono de prueba'); END;");
            return 0;
        });

        var response = await PostStore(api.Client, StoreBody(point, [Item(phone), Item(cable, 2)]));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(response));
        Assert.Equal((0, 0, 0), await StoreCounts(api)); // ni orden, ni líneas, ni hora
        Assert.Equal((1, 5), (await StockOf(api, phone), await StockOf(api, cable))); // lo que ya se había descontado se deshizo
    }

    // ---- TIE-02: cuentas para transferir ----

    [Fact]
    public async Task TIE_02_transfer_shows_the_active_accounts_with_bank_holder_and_number_and_never_the_inactive_ones()
    {
        using var api = await CreateStore();
        await NewAccount(api, "Banco Uno", "100-200-300", "FLT Technologies");
        await NewAccount(api, "Banco Viejo", "999-999-999", "Otro titular", active: false);
        await NewAccount(api, "Banco Dos", "400-500-600", "FLT Technologies SRL");
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);

        var response = await PostStore(api.Client, StoreBody(point, [Item(phone)], change: b => b["paymentMethod"] = "Transfer"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("Transfer", body.GetProperty("paymentMethod").GetString());
        var accounts = body.GetProperty("transferAccounts").GetProperty("accounts").EnumerateArray().ToArray();
        Assert.Equal(["Banco Dos", "Banco Uno"], accounts.Select(a => a.GetProperty("bank").GetString()).Order());
        var one = accounts.Single(a => a.GetProperty("bank").GetString() == "Banco Uno");
        Assert.Equal(("FLT Technologies", "100-200-300"), (one.GetProperty("holder").GetString(), one.GetProperty("number").GetString()));
        Assert.DoesNotContain("999-999-999", body.GetRawText());
        Assert.Equal(PaymentMethod.Transfer, (await Query(api, db => db.Orders.SingleAsync())).PaymentMethod);
    }

    [Fact]
    public async Task TIE_02_the_public_list_of_accounts_has_only_the_active_ones_and_only_bank_holder_and_number()
    {
        using var api = await CreateStore();
        await NewAccount(api, "Banco Uno", "100-200-300", "FLT Technologies");
        await NewAccount(api, "Banco Viejo", "999-999-999", "Otro titular", active: false);

        var response = await api.Client.GetAsync("/v1/bank-accounts"); // sin sesión

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var accounts = (await Json(response)).GetProperty("accounts").EnumerateArray().ToArray();
        var account = Assert.Single(accounts);
        Assert.Equal(["bank", "holder", "number"], account.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(("Banco Uno", "FLT Technologies", "100-200-300"), (account.GetProperty("bank").GetString(), account.GetProperty("holder").GetString(), account.GetProperty("number").GetString()));
    }

    [Fact]
    public async Task TIE_02_without_active_accounts_transfer_is_rejected_and_cash_still_works()
    {
        using var api = await CreateStore();
        await NewAccount(api, active: false);
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);
        Assert.Empty((await Json(await api.Client.GetAsync("/v1/bank-accounts"))).GetProperty("accounts").EnumerateArray());

        var transfer = await PostStore(api.Client, StoreBody(point, [Item(phone)], change: b => b["paymentMethod"] = "Transfer"));

        Assert.Equal(HttpStatusCode.BadRequest, transfer.StatusCode);
        Assert.Equal("SOLICITUD_INVALIDA", await Code(transfer));
        Assert.Equal(["paymentMethod"], await Fields(transfer));
        Assert.Equal((0, 0, 0), await StoreCounts(api));
        Assert.Equal(5, await StockOf(api, phone));
        Assert.Equal(HttpStatusCode.Created, (await PostStore(api.Client, StoreBody(point, [Item(phone)]))).StatusCode);
    }
}
