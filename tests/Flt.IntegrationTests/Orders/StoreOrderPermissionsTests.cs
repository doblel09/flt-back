using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Orders;

/// <summary>025, decisión 7: las órdenes del panel son visibles por tipo, como las facturas de 020. Reparación y equipos, de intercomunicación; tienda, de electrónicos.</summary>
public class StoreOrderPermissionsTests : StoreTestBase
{
    private sealed record Orders(OrdersApi Api, Guid Repair, Guid Equipment, Guid Store, Guid Point, Guid Phone) : IDisposable
    {
        public void Dispose() => Api.Dispose();
    }

    /// <summary>Una orden de cada tipo, las tres pendientes.</summary>
    private static async Task<Orders> OneOfEach()
    {
        var api = await CreateStore();
        var repair = (await Json(await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client))))).GetProperty("id").GetGuid();
        var intercom = await NewProduct(api);
        var equipment = await PlaceOrder(api, [Item(intercom)], "12:00", b => b["email"] = "equipo@correo.com");
        var phone = await NewElectronic(api);
        var point = await NewPoint(api);
        var store = await PlaceStore(api, point, [Item(phone)], "10:00", b => b["email"] = "tienda@correo.com");
        return new Orders(api, repair, equipment.Id, store.Id, point, phone);
    }

    private static async Task<string[]> ListedTypes(OrdersApi api, string role, string query = "")
    {
        var response = await Panel(api, HttpMethod.Get, query, role: role);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).EnumerateArray().Select(o => o.GetProperty("type").GetString()!).Order().ToArray();
    }

    [Fact]
    public async Task The_list_shows_each_role_the_types_of_its_area_only()
    {
        using var all = await OneOfEach();

        Assert.Equal(["Equipment", "Repair"], await ListedTypes(all.Api, "Technician"));
        Assert.Equal(["Store"], await ListedTypes(all.Api, "Salesperson"));
        Assert.Equal(["Equipment", "Repair", "Store"], await ListedTypes(all.Api, "Administrator"));
        Assert.Equal(["Store"], await ListedTypes(all.Api, "Salesperson", "?status=Pending"));
        Assert.Equal(["Equipment", "Repair"], await ListedTypes(all.Api, "Technician", "?status=Pending"));
        Assert.Empty(await ListedTypes(all.Api, "Salesperson", "?status=Closed"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await all.Api.Client.GetAsync("/v1/panel/orders")).StatusCode);
    }

    [Fact]
    public async Task The_list_row_of_a_store_order_has_the_pickup_and_no_appointment()
    {
        using var all = await OneOfEach();

        var row = (await Json(await Panel(all.Api, HttpMethod.Get, "", role: "Salesperson"))).EnumerateArray().Single();

        Assert.Equal((all.Store, "Store", "Pending", "Ana Pérez", 18500m, "Punto de prueba"),
            (row.GetProperty("id").GetGuid(), row.GetProperty("type").GetString(), row.GetProperty("status").GetString(), row.GetProperty("customer").GetString(), row.GetProperty("total").GetDecimal(), row.GetProperty("pickupPoint").GetString()));
        Assert.Equal(PickupUtc, row.GetProperty("pickupStart").GetDateTime().ToUniversalTime());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("appointmentStart").ValueKind);
    }

    [Fact]
    public async Task The_detail_is_for_the_area_of_its_type_and_a_store_order_shows_the_pickup_and_its_deadline()
    {
        using var all = await OneOfEach();

        foreach (var (role, id, expected) in new[]
                 {
                     ("Technician", all.Repair, HttpStatusCode.OK), ("Technician", all.Equipment, HttpStatusCode.OK), ("Technician", all.Store, HttpStatusCode.Forbidden),
                     ("Salesperson", all.Repair, HttpStatusCode.Forbidden), ("Salesperson", all.Equipment, HttpStatusCode.Forbidden), ("Salesperson", all.Store, HttpStatusCode.OK),
                     ("Administrator", all.Repair, HttpStatusCode.OK), ("Administrator", all.Equipment, HttpStatusCode.OK), ("Administrator", all.Store, HttpStatusCode.OK),
                 })
        {
            var response = await Panel(all.Api, HttpMethod.Get, $"/{id}", role: role);
            Assert.Equal(expected, response.StatusCode);
            if (expected == HttpStatusCode.Forbidden) Assert.Equal("ACCESO_DENEGADO", await Code(response));
        }

        var detail = await Detail(all.Api, all.Store, "Salesperson");
        Assert.Equal(("Store", "Compra de electrónicos", "", ""), (detail.GetProperty("type").GetString(), detail.GetProperty("service").GetString(), detail.GetProperty("address").GetString(), detail.GetProperty("city").GetString()));
        var pickup = detail.GetProperty("pickup");
        Assert.Equal((all.Point, "Punto de prueba", "2026-03-11", "10:00", "11:00"),
            (pickup.GetProperty("pointId").GetGuid(), pickup.GetProperty("pointName").GetString(), pickup.GetProperty("date").GetString(), pickup.GetProperty("start").GetString(), pickup.GetProperty("end").GetString()));
        Assert.Equal(PickupUtc.AddHours(48), pickup.GetProperty("releaseAt").GetDateTime().ToUniversalTime());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("appointment").ValueKind);
        Assert.Equal("Ana Pérez", detail.GetProperty("customer").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, (await Detail(all.Api, all.Repair, "Technician")).GetProperty("pickup").ValueKind);
        Assert.Equal((HttpStatusCode.NotFound, "ORDEN_NO_ENCONTRADA"), (HttpStatusCode.NotFound, await Code(await Panel(all.Api, HttpMethod.Get, $"/{Guid.NewGuid()}", role: "Salesperson"))));
    }

    public static TheoryData<string, string, string, object?> Actions => new()
    {
        { "POST", "/appointment/approve", "approve", null },
        { "POST", "/appointment/reject", "reject", new { reason = "Sin técnico" } },
        { "POST", "/appointment/propose", "propose", new { date = "2026-03-12", start = "09:00" } },
        { "POST", "/notes", "note", new { text = "Una nota" } },
        { "POST", "/evaluate", "evaluate", new { note = "Visita hecha" } },
        { "POST", "/payments", "payment", new { amount = 100m, method = "Cash" } },
        { "POST", "/initial-payment", "initial", new { amount = 100m, method = "Cash" } },
        { "POST", "/status", "status", new { status = "EnRoute" } },
        { "POST", "/close", "close", null },
        { "POST", "/cancel", "cancel", new { reason = "x" } },
        { "PUT", "/pickup", "pickup", new { pickupPointId = Guid.NewGuid(), date = "2026-03-11", start = "13:00" } },
    };

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task The_technician_cannot_act_on_a_store_order_and_the_salesperson_cannot_act_on_repairs_or_equipment(string method, string path, string name, object? body)
    {
        using var all = await OneOfEach();
        var verb = new HttpMethod(method);

        var technician = await Panel(all.Api, verb, $"/{all.Store}{path}", body, "Technician");
        var onRepair = await Panel(all.Api, verb, $"/{all.Repair}{path}", body, "Salesperson");
        var onEquipment = await Panel(all.Api, verb, $"/{all.Equipment}{path}", body, "Salesperson");

        foreach (var response in new[] { technician, onRepair, onEquipment })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("ACCESO_DENEGADO", await Code(response));
        }

        // Nada cambió: las tres siguen pendientes, sin notas, pagos ni cancelaciones, y la recogida sigue donde estaba.
        Assert.All(await Query(all.Api, db => db.Orders.AsNoTracking().ToListAsync()), o => Assert.Equal(OrderStatus.Pending, o.Status));
        Assert.Equal(0, await Query(all.Api, db => db.OrderNotes.CountAsync()));
        Assert.Equal(0, await Query(all.Api, db => db.Payments.CountAsync()));
        Assert.Equal(PickupUtc, (await OrderOf(all.Api, all.Store)).PickupAtUtc);
        Assert.Equal(4, await StockOf(all.Api, all.Phone));
        _ = name;
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public async Task Nobody_without_a_session_can_act(string method, string path, string name, object? body)
    {
        using var all = await OneOfEach();

        var response = await all.Api.Client.SendAsync(Request(new HttpMethod(method), $"/v1/panel/orders/{all.Store}{path}", null, body ?? (method == "POST" ? new { } : null)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        _ = name;
    }

    [Theory]
    [InlineData("/appointment/approve", null)]
    [InlineData("/appointment/reject", "reason")]
    [InlineData("/appointment/propose", "date")]
    [InlineData("/evaluate", null)]
    [InlineData("/payments", "amount")]
    [InlineData("/initial-payment", "amount")]
    [InlineData("/status", "status")]
    [InlineData("/close", null)]
    public async Task A_store_order_has_no_appointment_visit_or_payments_here_even_for_those_who_can_see_it(string path, string? field)
    {
        using var all = await OneOfEach();
        object body = field switch
        {
            "reason" => new { reason = "Sin técnico" },
            "date" => new { date = "2026-03-12", start = "09:00" },
            "amount" => new { amount = 100m, method = "Cash" },
            "status" => new { status = "EnRoute" },
            _ => new { },
        };

        foreach (var role in new[] { "Salesperson", "Administrator" })
        {
            var response = await Panel(all.Api, HttpMethod.Post, $"/{all.Store}{path}", body, role);
            Assert.Equal((HttpStatusCode.Conflict, "ESTADO_INVALIDO"), (response.StatusCode, await Code(response)));
        }

        Assert.Equal(OrderStatus.Pending, (await OrderOf(all.Api, all.Store)).Status);
        Assert.Equal(0, await Query(all.Api, db => db.Payments.CountAsync()));
    }

    [Fact]
    public async Task The_salesperson_and_the_administrator_can_write_notes_on_a_store_order_and_the_technician_cannot()
    {
        using var all = await OneOfEach();

        var salesperson = await Panel(all.Api, HttpMethod.Post, $"/{all.Store}/notes", new { text = "El cliente pasa por la tarde" }, "Salesperson");
        var technician = await Panel(all.Api, HttpMethod.Post, $"/{all.Store}/notes", new { text = "No debería" }, "Technician");

        Assert.Equal(HttpStatusCode.OK, salesperson.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, technician.StatusCode);
        Assert.Equal("El cliente pasa por la tarde", Assert.Single((await Json(salesperson)).GetProperty("notes").EnumerateArray()).GetProperty("text").GetString());
        // La nota es interna: el cliente no la ve.
        var code = (await OrderOf(all.Api, all.Store)).TrackingCode;
        Assert.DoesNotContain("tarde", (await Json(await Track(all.Api, HttpMethod.Get, code))).GetRawText());
    }

    [Fact]
    public async Task Repair_and_equipment_orders_keep_working_for_the_technician_as_before()
    {
        using var all = await OneOfEach();

        var approve = await Panel(all.Api, HttpMethod.Post, $"/{all.Repair}/appointment/approve", role: "Technician");
        var reject = await Panel(all.Api, HttpMethod.Post, $"/{all.Equipment}/appointment/reject", new { reason = "Sin cobertura" }, "Technician");

        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.Equal("Confirmed", (await Json(approve)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
        Assert.Equal("Cancelled", (await Json(reject)).GetProperty("status").GetString());
        Assert.Equal(OrderStatus.Pending, (await OrderOf(all.Api, all.Store)).Status);
    }
}
