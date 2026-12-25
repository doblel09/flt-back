using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Orders;

/// <summary>
/// Lo común de las pruebas de la compra con instalación (021). Hoy es martes 10 de marzo de 2026, 11:00 en Santo Domingo; las horas se
/// publican para mañana (miércoles 11, de 08:00 a 17:00). Las tarifas de la prueba: base RD$1,000 y RD$50 por km; el servicio de rutas mide 8.4 km.
/// </summary>
public abstract class EquipmentTestBase : OrdersTestBase
{
    protected static object Item(Guid productId, int quantity = 1) => new { productId, quantity };

    protected static async Task<Guid> NewProduct(
        OrdersApi api, string name = "Videoportero Kocom", decimal price = 6500m, int stock = 5, int installMinutes = 60, bool active = true,
        string area = "Intercom", string? category = "VideoIntercom")
    {
        var response = await api.Client.SendAsync(Request(HttpMethod.Post, "/v1/panel/products", "Administrator", new Dictionary<string, object?>
        {
            ["area"] = area, ["name"] = name, ["model"] = "M-1", ["category"] = area == "Intercom" ? category : null, ["price"] = price, ["stock"] = stock,
            ["installMinutes"] = area == "Intercom" ? installMinutes : 0, ["usage"] = area == "Intercom" ? null : "New", ["isActive"] = active, ["propertyTypes"] = Array.Empty<string>(), ["photoIds"] = Array.Empty<Guid>(),
        }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    protected static Task<int> StockOf(OrdersApi api, Guid productId) => Query(api, db => db.Products.Where(p => p.Id == productId).Select(p => p.Stock).SingleAsync());

    /// <summary>Una compra completa y válida; <paramref name="change"/> cambia, quita o agrega campos.</summary>
    protected static Dictionary<string, object?> EquipmentBody(Guid? holdId, object[] items, Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["address"] = "Calle Duarte 12, Los Mameyes", ["city"] = "Santo Domingo Este", ["reference"] = "Casa azul, portón negro",
            ["latitude"] = 18.4861, ["longitude"] = -69.8312, ["holdId"] = holdId,
            ["name"] = "Ana Pérez", ["phone"] = "809 555 0100", ["email"] = "ana@correo.com", ["paymentMethod"] = "Cash",
            ["acceptedTerms"] = true, ["items"] = items,
        };
        change?.Invoke(body);
        return body;
    }

    protected static Task<HttpResponseMessage> PostEquipment(HttpClient client, Dictionary<string, object?> body, string? forgedChatbotHeader = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/orders/equipment") { Content = JsonContent.Create(body) };
        if (forgedChatbotHeader is not null) request.Headers.Add("X-Chatbot-Client", forgedChatbotHeader); // BOT-09: no debe cambiar nada
        return client.SendAsync(request);
    }

    /// <summary>Aparta una hora de mañana con la duración que pide el carrito.</summary>
    protected static async Task<Guid> HoldFor(HttpClient client, object[] items, string start = "08:00")
    {
        var response = await client.PostAsJsonAsync("/v1/visits/holds", new { latitude = 18.4861, longitude = -69.8312, date = Tomorrow.ToString("yyyy-MM-dd"), start, items });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    protected sealed record Placed(Guid Id, string Code);

    protected static async Task<Placed> PlaceOrder(OrdersApi api, object[] items, string start = "08:00", Action<Dictionary<string, object?>>? change = null)
    {
        var response = await PostEquipment(api.Client, EquipmentBody(await HoldFor(api.Client, items, start), items, change));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Json(response);
        return new Placed(body.GetProperty("id").GetGuid(), body.GetProperty("trackingCode").GetString()!);
    }

    protected static Task<HttpResponseMessage> Panel(OrdersApi api, HttpMethod method, string path, object? body = null, string role = "Technician")
        => api.Client.SendAsync(Request(method, $"/v1/panel/orders{path}", role, body ?? (method == HttpMethod.Post ? new { } : null)));

    protected static Task<HttpResponseMessage> Track(OrdersApi api, HttpMethod method, string code, string path = "", object? body = null)
        => api.Client.SendAsync(Request(method, $"/v1/tracking/{code}{path}", null, body));

    protected static async Task<JsonElement[]> Lines(HttpResponseMessage response)
        => (await Json(response)).GetProperty("data").GetProperty("lines").EnumerateArray().ToArray();
}
