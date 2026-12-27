using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;
using Flt.Emails;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Orders;

/// <summary>EQU-02 a EQU-05: la compra de equipos con instalación (POST /v1/orders/equipment).</summary>
public class EquipmentOrderTests : EquipmentTestBase
{
    private static async Task<(int Orders, int Lines, int Appointments)> Counted(OrdersApi api)
        => await Query(api, async db => (await db.Orders.CountAsync(), await db.OrderLines.CountAsync(), await db.Appointments.CountAsync()));

    // ---- EQU-02: el carrito ----

    [Fact]
    public async Task EQU_02_more_units_than_the_stock_is_a_conflict_that_says_how_many_are_left_and_creates_nothing()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, "Videoportero Kocom", stock: 2);
        var items = new[] { Item(intercom, 3) };
        var hold = await HoldFor(api.Client, items);

        var response = await PostEquipment(api.Client, EquipmentBody(hold, items));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(response));
        var shortage = Assert.Single(await Lines(response));
        Assert.Equal(intercom, shortage.GetProperty("productId").GetGuid());
        Assert.Equal("Videoportero Kocom", shortage.GetProperty("name").GetString());
        Assert.Equal(2, shortage.GetProperty("available").GetInt32());
        Assert.Equal((0, 0, 0), await Counted(api));
        Assert.Equal(2, await StockOf(api, intercom));
        Assert.Equal(1, await Query(api, db => db.SlotHolds.CountAsync())); // la hora apartada sigue ahí para reintentar
    }

    [Fact]
    public async Task EQU_02_a_store_electronic_a_spare_part_or_an_inactive_product_is_rejected_and_names_the_items_field()
    {
        using var api = await CreateOrders();
        var electronic = await NewProduct(api, "Televisor", 9000m, 5, 60, true, "Electronics", null);
        var sparePart = await NewProduct(api, "Fuente 12V", 450m, 5, 30, true, "Intercom", "SparePart");
        var inactive = await NewProduct(api, "Lector viejo", 2000m, 5, 60, false, "Intercom", "AccessControl");
        var missing = Guid.NewGuid();

        foreach (var productId in new[] { electronic, sparePart, inactive, missing })
        {
            var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(productId)]));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("SOLICITUD_INVALIDA", await Code(response));
            Assert.Equal(["items"], await Fields(response));
        }

        Assert.Equal((0, 0, 0), await Counted(api));
        Assert.Equal(5, await StockOf(api, electronic));
    }

    [Fact]
    public async Task EQU_02_an_equipment_without_installation_minutes_cannot_be_ordered_and_invites_to_whatsapp()
    {
        using var api = await CreateOrders();
        var undefined = await NewProduct(api, "Control de acceso Zeta", installMinutes: 0);

        var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(undefined)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("PRODUCTO_SIN_INSTALACION", body.GetProperty("code").GetString());
        Assert.Contains("Control de acceso Zeta", body.GetProperty("message").GetString());
        Assert.Contains("WhatsApp", body.GetProperty("message").GetString());
        Assert.Equal(undefined, body.GetProperty("data").GetProperty("productId").GetGuid());
        Assert.Equal((0, 0, 0), await Counted(api));
    }

    [Fact]
    public async Task EQU_02_an_empty_cart_or_quantities_out_of_range_name_the_items_field()
    {
        using var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "100");
        var intercom = await NewProduct(api, stock: 50);

        foreach (var items in new[] { Array.Empty<object>(), [Item(intercom, 0)], [Item(intercom, 11)], [Item(intercom, -1)], [Item(intercom, 6), Item(intercom, 5)] })
        {
            var response = await PostEquipment(api.Client, EquipmentBody(null, items));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["items"], await Fields(response));
        }

        var withoutItems = await PostEquipment(api.Client, EquipmentBody(null, [], b => b.Remove("items")));
        Assert.Equal(["items"], await Fields(withoutItems));
        Assert.Equal(50, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_02_the_same_equipment_twice_is_one_line_with_the_units_added()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 10);

        var order = await PlaceOrder(api, [Item(intercom, 1), Item(intercom, 2)]);

        var line = await Query(api, db => db.OrderLines.SingleAsync(l => l.OrderId == order.Id));
        Assert.Equal(3, line.Quantity);
        Assert.Equal(7, await StockOf(api, intercom));
    }

    // ---- EQU-03: la orden y su total ----

    [Fact]
    public async Task EQU_03_two_equipments_of_6500_at_8_4_km_total_13000_without_base_fee_or_distance_fee()
    {
        using var api = await CreateOrders();
        await SetRates(api.Client); // base 1000, 50 por km: la base no debe aparecer en el total
        var intercom = await NewProduct(api, price: 6500m);
        var items = new[] { Item(intercom, 2) };

        var response = await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items), items));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("0001", body.GetProperty("number").GetString());
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(13000m, body.GetProperty("total").GetDecimal());
        Assert.Equal("Pending", body.GetProperty("appointment").GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("trackingCode").GetString()));

        var order = await Query(api, db => db.Orders.SingleAsync());
        Assert.Equal(OrderType.Equipment, order.Type);
        Assert.Equal(OrderChannel.Web, order.Channel);
        Assert.Equal((8.4m, 0m, 0m, 13000m), (order.DistanceKm, order.BaseFee, order.DistanceFee, order.Total));
        Assert.Equal(PaymentMethod.Cash, order.PaymentMethod);
        Assert.Equal(0, await Query(api, db => db.RepairRequests.CountAsync())); // una compra no tiene solicitud de reparación
        var line = await Query(api, db => db.OrderLines.SingleAsync());
        Assert.Equal((intercom, "Videoportero Kocom", 2, 6500m, 60), (line.ProductId, line.ProductName, line.Quantity, line.UnitPrice, line.InstallMinutes));
    }

    [Fact]
    public async Task EQU_03_the_order_keeps_the_price_and_name_of_the_moment_even_if_the_product_changes_later()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, "Videoportero Kocom", 6500m);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var update = await api.Client.SendAsync(Request(HttpMethod.Put, $"/v1/panel/products/{intercom}", "Administrator", new Dictionary<string, object?>
        {
            ["area"] = "Intercom", ["name"] = "Videoportero Kocom V2", ["model"] = "M-2", ["category"] = "VideoIntercom", ["price"] = 9900m, ["stock"] = 3,
            ["installMinutes"] = 90, ["isActive"] = false, ["propertyTypes"] = Array.Empty<string>(), ["photoIds"] = Array.Empty<Guid>(),
        }));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var detail = await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"));
        var line = Assert.Single(detail.GetProperty("lines").EnumerateArray());
        Assert.Equal(("Videoportero Kocom", 2, 6500m, 13000m), (line.GetProperty("name").GetString(), line.GetProperty("quantity").GetInt32(), line.GetProperty("unitPrice").GetDecimal(), line.GetProperty("subtotal").GetDecimal()));
        Assert.Equal(13000m, detail.GetProperty("total").GetDecimal());
        var tracked = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal(6500m, tracked.GetProperty("lines")[0].GetProperty("unitPrice").GetDecimal());
        Assert.Equal(13000m, tracked.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task EQU_03_several_equipments_add_up_and_the_distance_changes_with_the_route()
    {
        using var api = await CreateOrders();
        api.Travel.Meters = 12300; // 12.3 km: se guarda, sin tarifa
        var intercom = await NewProduct(api, "Videoportero", 6500m);
        var lock1 = await NewProduct(api, "Cerradura", 1250.50m);

        var order = await PlaceOrder(api, [Item(intercom, 1), Item(lock1, 3)]);

        var stored = await Query(api, db => db.Orders.SingleAsync(o => o.Id == order.Id));
        Assert.Equal((12.3m, 0m, 10251.50m), (stored.DistanceKm, stored.DistanceFee, stored.Total)); // 6500 + 3 × 1250.50 + 615
    }

    [Fact]
    public async Task EQU_03_the_server_ignores_any_price_name_or_total_sent_by_the_client()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, price: 6500m);
        var items = new object[] { new { productId = intercom, quantity = 1, unitPrice = 1m, name = "Gratis" } };

        var response = await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items), items, b => b["total"] = 1));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(6500m, (await Json(response)).GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task EQU_06_a_covered_order_at_14_9_km_never_adds_distance_to_the_total()
    {
        using var api = await CreateOrders();
        await SetRates(api.Client); // base 1000 y 50 por km: nada de eso entra en una compra de equipos
        api.Travel.Meters = 14900;
        var intercom = await NewProduct(api, price: 6500m);

        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var stored = await Query(api, db => db.Orders.SingleAsync(o => o.Id == order.Id));
        Assert.Equal((14.9m, 0m, 0m, 13000m), (stored.DistanceKm, stored.BaseFee, stored.DistanceFee, stored.Total));
    }

    [Fact]
    public async Task EQU_06_an_address_out_of_the_zone_still_offers_whatsapp_and_creates_nothing()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);
        api.Travel.Meters = 15100;

        var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)]));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("FUERA_DE_COBERTURA", body.GetProperty("code").GetString());
        Assert.Equal(15, body.GetProperty("data").GetProperty("coverageKm").GetInt32());
        Assert.Equal((0, 0, 0), await Counted(api));
    }

    [Fact]
    public async Task EQU_06_a_repair_at_8_4_km_still_charges_the_base_fee_and_the_distance()
    {
        using var api = await CreateOrders();
        var created = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));

        var stored = await Query(api, db => db.Orders.SingleAsync(o => o.Id == created.GetProperty("id").GetGuid()));

        Assert.Equal((8.4m, 1000m, 420m, 1420m), (stored.DistanceKm, stored.BaseFee, stored.DistanceFee, stored.Total));
    }

    [Fact]
    public async Task EQU_03_an_address_out_of_the_zone_is_not_accepted_and_the_stock_does_not_change()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);
        api.Travel.Meters = 15100;

        var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)]));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("FUERA_DE_COBERTURA", await Code(response));
        Assert.Equal((0, 0, 0), await Counted(api));
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_03_if_the_route_service_fails_the_order_is_saved_without_appointment_and_charge_but_the_stock_is_reserved()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);
        api.Travel.Fails = true;

        var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom, 2)]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("appointment").ValueKind);
        var order = await Query(api, db => db.Orders.SingleAsync());
        Assert.Equal((null, null, null, null), (order.DistanceKm, order.BaseFee, order.DistanceFee, order.Total));
        Assert.Equal(1, await Query(api, db => db.OrderLines.CountAsync()));
        Assert.Equal(0, await Query(api, db => db.Appointments.CountAsync()));
        Assert.Equal(3, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_03_without_a_measured_route_more_units_than_the_stock_is_still_a_conflict()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 1);
        api.Travel.Fails = true;

        var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom, 2)]));

        Assert.Equal("EXISTENCIA_INSUFICIENTE", await Code(response));
        Assert.Equal((0, 0, 0), await Counted(api));
        Assert.Equal(1, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_03_a_covered_order_without_a_hold_names_the_hold_field()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);

        var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["holdId"], await Fields(response));
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_03_a_reference_longer_than_the_limit_is_a_400_that_names_the_field_and_creates_nothing()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);

        var response = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)], b => b["reference"] = new string('x', 201)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["reference"], await Fields(response));
        Assert.Equal((0, 0, 0), await Counted(api));
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_03_every_missing_required_field_is_named_at_once_and_the_terms_are_required()
    {
        using var api = await CreateOrders();

        var all = await PostEquipment(api.Client, new Dictionary<string, object?> { ["acceptedTerms"] = false });
        Assert.Equal(HttpStatusCode.BadRequest, all.StatusCode);
        Assert.Equal(["address", "city", "location", "name", "phone", "paymentMethod", "acceptedTerms", "items"], await Fields(all));

        var intercom = await NewProduct(api);
        var terms = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)], b => b["acceptedTerms"] = false));
        Assert.Equal(["acceptedTerms"], await Fields(terms));
        var phone = await PostEquipment(api.Client, EquipmentBody(null, [Item(intercom)], b => { b["phone"] = "123"; b["email"] = "ana"; }));
        Assert.Equal(["phone", "email"], await Fields(phone));
        Assert.Equal((0, 0, 0), await Counted(api));
    }

    [Fact]
    public async Task BOT_09_EQU_03_a_chatbot_header_does_not_change_the_channel_and_the_emails_describe_the_purchase()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, "Videoportero Kocom", 6500m);
        var items = new[] { Item(intercom, 2) };
        await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items), items, b => b["name"] = "Ana <b>Pérez</b>"), forgedChatbotHeader: "bot-1");

        Assert.Equal(OrderChannel.Web, (await Query(api, db => db.Orders.SingleAsync())).Channel);
        var queued = await Query(api, db => db.OutgoingEmails.ToListAsync());
        Assert.Equal(2, queued.Count);
        using var scope = api.Factory.Services.CreateScope();
        var renderer = new BlazorEmailRenderer(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var providers = scope.ServiceProvider.GetServices<IEmailModelProvider>().ToDictionary(p => p.Template);

        var customerMail = await renderer.RenderAsync(await providers[EmailTemplate.OrderReceived].BuildAsync(queued.Single(e => e.Template == EmailTemplate.OrderReceived)));
        var technicianMail = await renderer.RenderAsync(await providers[EmailTemplate.NewOrder].BuildAsync(queued.Single(e => e.Template == EmailTemplate.NewOrder)));

        foreach (var text in new[] { "0001", "Compra de equipos con instalación", "Miércoles 11, 8:00 a. m.", "RD$13,000", "Total de tu compra" })
            Assert.Contains(text, customerMail.Text);
        Assert.DoesNotContain("Pagas después de recibir la visita", customerMail.Text);
        Assert.DoesNotContain("<b>", customerMail.Html);
        foreach (var text in new[] { "Equipos: 2 × Videoportero Kocom", "RD$13,000", "Miércoles 11, 8:00 a. m." })
            Assert.Contains(text, technicianMail.Text);
        Assert.DoesNotContain("Síntomas", technicianMail.Text);
    }

    [Fact]
    public async Task EQU_03_the_usage_limit_of_the_orders_applies()
    {
        using var api = await CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "2");
        var intercom = await NewProduct(api, stock: 20);
        object[] items = [Item(intercom)];
        await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items, "08:00"), items));
        await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items, "10:00"), items));

        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items, "12:00"), items))).StatusCode);
    }

    [Fact]
    public async Task EQU_03_the_same_email_is_the_same_customer_for_repairs_and_purchases()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);
        Assert.Equal(HttpStatusCode.Created, (await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, "08:00")))).StatusCode);

        await PlaceOrder(api, [Item(intercom)], "10:00", b => b["name"] = "Ana M. Pérez");

        var customer = await Query(api, db => db.Customers.SingleAsync());
        Assert.Equal("Ana M. Pérez", customer.Name);
        Assert.Equal(2, await Query(api, db => db.Orders.CountAsync(o => o.CustomerId == customer.Id)));
    }

    // ---- EQU-04: la duración de la cita ----

    [Fact]
    public async Task EQU_04_two_equipments_of_60_minutes_offer_slots_of_120_minutes()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, installMinutes: 60);

        var response = await api.Client.PostAsJsonAsync("/v1/visits/slots", new { latitude = 18.4861, longitude = -69.8312, items = new[] { Item(intercom, 2) } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var day = (await Json(response)).GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Tomorrow.ToString("yyyy-MM-dd"));
        var slots = day.GetProperty("slots").EnumerateArray().Select(s => (s.GetProperty("start").GetString(), s.GetProperty("end").GetString())).ToArray();
        Assert.Equal(("08:00", "10:00"), slots.First());
        Assert.Equal(("15:00", "17:00"), slots.Last()); // 15:30 ya no cabe: la instalación termina después de las 17:00
        Assert.DoesNotContain(slots, s => s.Item1 == "15:30");
    }

    [Fact]
    public async Task EQU_04_the_duration_adds_up_the_minutes_of_every_unit_of_every_line()
    {
        using var api = await CreateOrders();
        var a = await NewProduct(api, "Videoportero", installMinutes: 60);
        var b = await NewProduct(api, "Lector", installMinutes: 45);

        var response = await api.Client.PostAsJsonAsync("/v1/visits/holds", new
        {
            latitude = 18.4861, longitude = -69.8312, date = Tomorrow.ToString("yyyy-MM-dd"), start = "08:00", items = new[] { Item(a, 2), Item(b, 2) },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("11:30", (await Json(response)).GetProperty("end").GetString()); // 2 × 60 + 2 × 45 = 210 minutos
    }

    [Fact]
    public async Task EQU_04_the_appointment_of_the_order_lasts_120_minutes()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, installMinutes: 60);

        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var appointment = await Query(api, db => db.Appointments.SingleAsync(a => a.OrderId == order.Id));
        Assert.Equal(TimeSpan.FromMinutes(120), appointment.EndUtc - appointment.StartUtc);
        var detail = await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"));
        Assert.Equal(("08:00", "10:00"), (detail.GetProperty("appointment").GetProperty("start").GetString(), detail.GetProperty("appointment").GetProperty("end").GetString()));
        var tracked = await Json(await Track(api, HttpMethod.Get, order.Code));
        Assert.Equal("10:00", tracked.GetProperty("appointment").GetProperty("end").GetString());
    }

    [Fact]
    public async Task EQU_04_the_slot_taken_by_a_long_installation_blocks_the_whole_duration_for_the_next_customer()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, installMinutes: 60, stock: 10);
        await PlaceOrder(api, [Item(intercom, 2)], "08:00");

        var next = await SlotsOn(api.Client, Tomorrow); // una visita de 60 minutos

        Assert.DoesNotContain("09:00", next);
        Assert.DoesNotContain("10:00", next); // 8:00-10:00 más el viaje de 35 minutos y el margen de 15
        Assert.Contains("11:00", next);
    }

    [Fact]
    public async Task EQU_04_a_hold_shorter_than_the_installation_is_rejected_and_nothing_is_created()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, installMinutes: 60);
        var shortHold = await HoldId(api.Client); // la visita de evaluación: 60 minutos
        var items = new[] { Item(intercom, 2) };

        var response = await PostEquipment(api.Client, EquipmentBody(shortHold, items));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("HORA_NO_DISPONIBLE", await Code(response));
        Assert.True((await Json(response)).GetProperty("data").TryGetProperty("days", out _));
        Assert.Equal((0, 0, 0), await Counted(api));
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_04_the_slots_and_holds_with_invalid_items_name_the_items_field()
    {
        using var api = await CreateOrders();
        var electronic = await NewProduct(api, "Televisor", 9000m, 5, 60, true, "Electronics", null);
        var undefined = await NewProduct(api, "Sin minutos", installMinutes: 0);

        var slots = await api.Client.PostAsJsonAsync("/v1/visits/slots", new { latitude = 18.4861, longitude = -69.8312, items = new[] { Item(electronic) } });
        Assert.Equal(HttpStatusCode.BadRequest, slots.StatusCode);
        Assert.Equal(["items"], await Fields(slots));
        var empty = await api.Client.PostAsJsonAsync("/v1/visits/slots", new { latitude = 18.4861, longitude = -69.8312, items = Array.Empty<object>() });
        Assert.Equal(["items"], await Fields(empty));
        var hold = await api.Client.PostAsJsonAsync("/v1/visits/holds", new { latitude = 18.4861, longitude = -69.8312, date = Tomorrow.ToString("yyyy-MM-dd"), start = "08:00", items = new[] { Item(undefined) } });
        Assert.Equal("PRODUCTO_SIN_INSTALACION", await Code(hold));
        Assert.Equal(0, await Query(api, db => db.SlotHolds.CountAsync()));
    }

    [Fact]
    public async Task EQU_04_slots_without_items_still_offer_the_60_minute_evaluation()
    {
        using var api = await CreateOrders();

        var response = await PostSlots(api.Client);

        var day = (await Json(response)).GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Tomorrow.ToString("yyyy-MM-dd"));
        Assert.Equal("09:00", day.GetProperty("slots")[0].GetProperty("end").GetString());
        Assert.Equal("16:00", day.GetProperty("slots").EnumerateArray().Last().GetProperty("start").GetString());
    }

    // ---- EQU-05: la existencia ----

    [Fact]
    public async Task EQU_05_creating_the_order_lowers_the_available_stock()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);

        await PlaceOrder(api, [Item(intercom, 2)]);

        Assert.Equal(3, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_05_the_customer_cancelling_an_order_of_two_equipments_gives_back_two_and_only_once()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);
        Assert.Equal(3, await StockOf(api, intercom));

        var cancel = await Track(api, HttpMethod.Delete, order.Code, "/appointment");

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal("Cancelled", (await Json(cancel)).GetProperty("status").GetString());
        Assert.Equal(5, await StockOf(api, intercom));
        Assert.True((await Query(api, db => db.Orders.SingleAsync())).StockRestored);

        var again = await Track(api, HttpMethod.Delete, order.Code, "/appointment");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_05_rejecting_the_appointment_gives_the_stock_back_once()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var reject = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/reject", new { reason = "No cubrimos esa zona por ahora." });

        Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
        Assert.Equal(5, await StockOf(api, intercom));
        Assert.Equal(HttpStatusCode.Conflict, (await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/reject", new { reason = "Otra vez" })).StatusCode);
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_05_declining_the_proposed_hour_gives_the_stock_back_once()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);
        var propose = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.ToString("yyyy-MM-dd"), start = "13:00" });
        Assert.Equal(HttpStatusCode.OK, propose.StatusCode);
        Assert.Equal(3, await StockOf(api, intercom));

        var decline = await Track(api, HttpMethod.Post, order.Code, "/response", new { accept = false });

        Assert.Equal(HttpStatusCode.OK, decline.StatusCode);
        Assert.Equal(5, await StockOf(api, intercom));
        Assert.Equal(HttpStatusCode.Conflict, (await Track(api, HttpMethod.Post, order.Code, "/response", new { accept = false })).StatusCode);
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_05_accepting_the_proposed_hour_keeps_the_stock_reserved_and_the_proposal_lasts_as_long_as_the_installation()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var propose = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.ToString("yyyy-MM-dd"), start = "13:00" });
        Assert.Equal(("13:00", "15:00"), (await Json(propose)).GetProperty("appointment") is var a ? (a.GetProperty("start").GetString(), a.GetProperty("end").GetString()) : default);

        var accept = await Track(api, HttpMethod.Post, order.Code, "/response", new { accept = true });

        Assert.Equal("Confirmed", (await Json(accept)).GetProperty("status").GetString());
        Assert.Equal(3, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_05_an_order_without_appointment_cancelled_from_the_panel_flow_does_not_double_count()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);
        var first = await PlaceOrder(api, [Item(intercom, 2)], "08:00");
        var second = await PlaceOrder(api, [Item(intercom, 3)], "13:00");
        Assert.Equal(0, await StockOf(api, intercom));

        Assert.Equal(HttpStatusCode.OK, (await Track(api, HttpMethod.Delete, first.Code, "/appointment")).StatusCode);
        Assert.Equal(2, await StockOf(api, intercom));
        Assert.Equal(HttpStatusCode.OK, (await Panel(api, HttpMethod.Post, $"/{second.Id}/appointment/reject", new { reason = "Sin cobertura" })).StatusCode);
        Assert.Equal(5, await StockOf(api, intercom));
    }

    [Fact]
    public async Task EQU_05_cancelling_a_repair_order_does_not_touch_any_stock()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 5);
        var created = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));

        var cancel = await Track(api, HttpMethod.Delete, created.GetProperty("trackingCode").GetString()!, "/appointment");

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(5, await StockOf(api, intercom));
        Assert.False((await Query(api, db => db.Orders.SingleAsync())).StockRestored);
    }

    [Fact]
    public async Task EQU_05_a_product_cannot_go_negative_when_two_equipments_of_the_cart_compete_for_the_same_stock()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, stock: 3);
        await PlaceOrder(api, [Item(intercom, 3)], "08:00");
        var items = new[] { Item(intercom, 1) };
        var hold = await HoldFor(api.Client, items, "13:00");

        var response = await PostEquipment(api.Client, EquipmentBody(hold, items, b => b["email"] = "otra@correo.com"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, (await Lines(response)).Single().GetProperty("available").GetInt32());
        Assert.Equal(0, await StockOf(api, intercom));
        Assert.Equal(1, await Query(api, db => db.OrderLines.CountAsync()));
    }

    // ---- Panel y seguimiento de una compra ----

    [Fact]
    public async Task The_panel_lists_and_shows_the_equipment_order_with_its_lines_distance_and_total()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, "Videoportero Kocom", 6500m);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var list = await Json(await Panel(api, HttpMethod.Get, ""));
        Assert.Equal("Equipment", list[0].GetProperty("type").GetString());
        var detail = await Json(await Panel(api, HttpMethod.Get, $"/{order.Id}"));

        Assert.Equal("Equipment", detail.GetProperty("type").GetString());
        Assert.Equal("Compra de equipos con instalación", detail.GetProperty("service").GetString());
        Assert.Equal((8.4m, 0m, 0m, 13000m), (detail.GetProperty("distanceKm").GetDecimal(), detail.GetProperty("baseFee").GetDecimal(), detail.GetProperty("distanceFee").GetDecimal(), detail.GetProperty("total").GetDecimal()));
        Assert.Equal(0, detail.GetProperty("symptoms").GetArrayLength());
        Assert.Equal("Videoportero Kocom", detail.GetProperty("lines")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task The_tracking_of_an_equipment_order_shows_the_lines_and_the_distance_without_private_data()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api, "Videoportero Kocom", 6500m);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var response = await Track(api, HttpMethod.Get, order.Code);

        var text = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal(("Equipment", "Compra de equipos con instalación", 13000m, 8.4m, 0m),
            (body.GetProperty("type").GetString(), body.GetProperty("service").GetString(), body.GetProperty("total").GetDecimal(), body.GetProperty("distanceKm").GetDecimal(), body.GetProperty("distanceFee").GetDecimal()));
        var line = body.GetProperty("lines")[0];
        Assert.Equal(("Videoportero Kocom", 2, 6500m, 13000m), (line.GetProperty("name").GetString(), line.GetProperty("quantity").GetInt32(), line.GetProperty("unitPrice").GetDecimal(), line.GetProperty("subtotal").GetDecimal()));
        foreach (var forbidden in new[] { "phone", "email", "latitude", "longitude", "productId", "ana@correo.com" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_repair_order_keeps_its_panel_and_tracking_as_before_with_no_lines()
    {
        using var api = await CreateOrders();
        var created = await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))));

        var detail = await Json(await Panel(api, HttpMethod.Get, $"/{created.GetProperty("id").GetGuid()}"));
        var tracked = await Json(await Track(api, HttpMethod.Get, created.GetProperty("trackingCode").GetString()!));

        Assert.Equal(("Repair", "Evaluación de intercomunicador", 1000m), (detail.GetProperty("type").GetString(), detail.GetProperty("service").GetString(), detail.GetProperty("baseFee").GetDecimal()));
        Assert.Equal(0, detail.GetProperty("lines").GetArrayLength());
        Assert.Equal(("Repair", "Kocom", 1420m), (tracked.GetProperty("type").GetString(), tracked.GetProperty("brand").GetString(), tracked.GetProperty("total").GetDecimal()));
        Assert.Equal(0, tracked.GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task An_equipment_order_is_approved_but_cannot_be_evaluated_or_closed_and_the_api_answers_invalid_state()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);
        Assert.Equal(HttpStatusCode.OK, (await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/approve")).StatusCode);

        var evaluate = await Panel(api, HttpMethod.Post, $"/{order.Id}/evaluate", new { note = "Instalado" });
        var close = await Panel(api, HttpMethod.Post, $"/{order.Id}/close");

        foreach (var response in new[] { evaluate, close })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("ESTADO_INVALIDO", await Code(response));
        }

        var status = await Query(api, db => db.Orders.Select(o => o.Status).SingleAsync());
        Assert.Equal(OrderStatus.Confirmed, status);
    }

    [Fact]
    public async Task The_panel_can_add_notes_and_propose_another_hour_to_an_equipment_order()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        Assert.Equal(HttpStatusCode.OK, (await Panel(api, HttpMethod.Post, $"/{order.Id}/notes", new { text = "Llamar antes de ir" })).StatusCode);
        var propose = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.ToString("yyyy-MM-dd"), start = "14:00" });

        Assert.Equal(HttpStatusCode.OK, propose.StatusCode);
        var appointment = await Query(api, db => db.Appointments.SingleAsync(a => a.OrderId == order.Id));
        Assert.Equal((AppointmentStatus.Proposed, TimeSpan.FromMinutes(120)), (appointment.Status, appointment.EndUtc - appointment.StartUtc));
    }

    [Fact]
    public async Task A_proposed_hour_that_does_not_fit_the_whole_installation_is_not_offered()
    {
        using var api = await CreateOrders();
        var intercom = await NewProduct(api);
        var order = await PlaceOrder(api, [Item(intercom, 2)]);

        var propose = await Panel(api, HttpMethod.Post, $"/{order.Id}/appointment/propose", new { date = Tomorrow.ToString("yyyy-MM-dd"), start = "16:00" }); // 16:00-18:00 no cabe en 08:00-17:00

        Assert.Equal(HttpStatusCode.Conflict, propose.StatusCode);
        Assert.Equal("HORA_NO_DISPONIBLE", await Code(propose));
    }
}
