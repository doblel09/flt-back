using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Orders;
using Flt.Domain.Orders;
using Flt.Domain.Pickup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Orders;

/// <summary>
/// Lo común de las pruebas de la orden de tienda (025). Hoy es martes 10 de marzo de 2026, 11:00 en Santo Domingo (15:00 UTC). Las horas de los
/// puntos se publican para mañana (miércoles 11, de 08:00 a 17:00): se recoge a las 10:00 locales = 14:00 UTC.
/// </summary>
public abstract class StoreTestBase : EquipmentTestBase
{
    /// <summary>La hora de recogida usual de las pruebas: miércoles 11 a las 10:00 locales.</summary>
    protected static readonly DateTime PickupUtc = new(2026, 3, 11, 14, 0, 0, DateTimeKind.Utc);

    /// <summary>La API de las pruebas con el límite de uso de las órdenes muy alto: estas pruebas ordenan muchas veces.</summary>
    protected static Task<OrdersApi> CreateStore() => CreateOrders(s => s["RateLimits:Orders:PermitLimit"] = "1000");

    protected static Task<HttpResponseMessage> AsSalesperson(OrdersApi api, HttpMethod method, string url, object? body = null)
        => api.Client.SendAsync(Request(method, url, "Salesperson", body));

    protected static Task<HttpResponseMessage> AsAdministrator(OrdersApi api, HttpMethod method, string url, object? body = null)
        => api.Client.SendAsync(Request(method, url, "Administrator", body));

    /// <summary>Un electrónico activo y nuevo; <paramref name="area"/> cambia al área de intercomunicación para probar que no se vende aquí.</summary>
    protected static Task<Guid> NewElectronic(OrdersApi api, string name = "Teléfono de prueba", decimal price = 18500m, int stock = 5, bool active = true)
        => NewProduct(api, name, price, stock, 0, active, "Electronics", null);

    /// <summary>Un punto activo con las horas de mañana publicadas (08:00 a 17:00) y el cupo dado.</summary>
    protected static async Task<Guid> NewPoint(OrdersApi api, int capacity = 2, bool active = true, string name = "Punto de prueba", bool publish = true)
    {
        var body = new { name, address = "Calle Ficticia 123, Santo Domingo Este", hourlyCapacity = capacity, latitude = 18.4861, longitude = -69.8312 };
        var created = await AsAdministrator(api, HttpMethod.Post, "/v1/panel/pickup-points", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await Json(created)).GetProperty("id").GetGuid();
        if (publish)
        {
            var response = await AsSalesperson(api, HttpMethod.Put, $"/v1/panel/pickup-points/{id}/availability",
                new { date = Tomorrow.ToString("yyyy-MM-dd"), blocks = new[] { new { start = "08:00", end = "17:00" } } });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        if (!active) Assert.Equal(HttpStatusCode.OK, (await AsAdministrator(api, HttpMethod.Put, $"/v1/panel/pickup-points/{id}", new { name, address = body.address, hourlyCapacity = capacity, isActive = false, latitude = 18.4861, longitude = -69.8312 })).StatusCode);
        return id;
    }

    protected static async Task NewAccount(OrdersApi api, string bank = "Banco de Prueba", string number = "000-111-222", string holder = "FLT Pruebas", bool active = true)
    {
        var created = await AsAdministrator(api, HttpMethod.Post, "/v1/panel/bank-accounts", new { bank, number, holder });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        if (!active)
        {
            var id = (await Json(created)).GetProperty("id").GetGuid();
            Assert.Equal(HttpStatusCode.OK, (await AsAdministrator(api, HttpMethod.Put, $"/v1/panel/bank-accounts/{id}", new { bank, number, holder, isActive = false })).StatusCode);
        }
    }

    /// <summary>Una orden completa y válida; <paramref name="change"/> cambia, quita o agrega campos.</summary>
    protected static Dictionary<string, object?> StoreBody(Guid? point, object[] items, string start = "10:00", Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["pickupPointId"] = point, ["date"] = Tomorrow.ToString("yyyy-MM-dd"), ["start"] = start,
            ["name"] = "Ana Pérez", ["phone"] = "809 555 0100", ["email"] = "ana@correo.com", ["paymentMethod"] = "Cash",
            ["acceptedTerms"] = true, ["items"] = items,
        };
        change?.Invoke(body);
        return body;
    }

    protected static Task<HttpResponseMessage> PostStore(HttpClient client, Dictionary<string, object?> body, string? forgedChatbotHeader = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/orders/store") { Content = JsonContent.Create(body) };
        if (forgedChatbotHeader is not null) request.Headers.Add("X-Chatbot-Client", forgedChatbotHeader); // BOT-09: no debe cambiar nada
        return client.SendAsync(request);
    }

    protected static async Task<Placed> PlaceStore(OrdersApi api, Guid point, object[] items, string start = "10:00", Action<Dictionary<string, object?>>? change = null)
    {
        var response = await PostStore(api.Client, StoreBody(point, items, start, change));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        return new Placed(body.GetProperty("id").GetGuid(), body.GetProperty("trackingCode").GetString()!);
    }

    protected static Task<IReadOnlyList<PickupBooking>> BookingsOf(OrdersApi api, Guid? orderId = null)
        => Query<IReadOnlyList<PickupBooking>>(api, async db => await db.PickupBookings.AsNoTracking().Where(b => orderId == null || b.OrderId == orderId).ToListAsync());

    protected static Task<Order> OrderOf(OrdersApi api, Guid id) => Query(api, db => db.Orders.AsNoTracking().SingleAsync(o => o.Id == id));

    protected static async Task<(int Orders, int Lines, int Bookings)> StoreCounts(OrdersApi api)
        => await Query(api, async db => (await db.Orders.CountAsync(), await db.OrderLines.CountAsync(), await db.PickupBookings.CountAsync()));

    /// <summary>Corre la tarea de liberación una vez, como lo haría el servicio de fondo.</summary>
    protected static async Task<int> RunRelease(OrdersApi api)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IStoreOrderService>().ReleaseDueAsync(CancellationToken.None);
    }

    protected static void SetNow(OrdersApi api, DateTime utc) => api.Factory.Clock.Set(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    protected static async Task<string[]> EmailRecipients(OrdersApi api, Flt.Domain.EmailTemplate template)
        => await Query(api, async db => (await db.OutgoingEmails.Where(e => e.Template == template).ToListAsync()).Select(e => e.Recipient).OrderBy(r => r).ToArray());

    protected static async Task<JsonElement> Detail(OrdersApi api, Guid id, string role = "Administrator")
    {
        var response = await Panel(api, HttpMethod.Get, $"/{id}", role: role);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

}
