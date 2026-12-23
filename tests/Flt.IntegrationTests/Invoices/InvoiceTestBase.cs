using System.Net;
using System.Text.Json;
using Flt.IntegrationTests.Orders;

namespace Flt.IntegrationTests.Invoices;

/// <summary>Lo común de las pruebas de facturas. Hoy es martes 10 de marzo de 2026, 11:00 en Santo Domingo; la visita de una orden cuesta RD$1,420 (base 1,000 + 8.4 km × 50).</summary>
public abstract class InvoiceTestBase : OrdersTestBase
{
    protected const string Invoices = "/v1/panel/invoices";

    protected static Task<HttpResponseMessage> Send(OrdersApi api, HttpMethod method, string path, object? body = null, string role = "Administrator")
        => api.Client.SendAsync(Request(method, path, role, body ?? (method == HttpMethod.Post ? new { } : null)));

    protected static object Line(string description = "Mano de obra", int quantity = 1, decimal unitPrice = 1000m) => new { description, quantity, unitPrice };

    /// <summary>Una factura en blanco, con cliente y una línea; <paramref name="change"/> cambia, quita o agrega campos.</summary>
    protected static Dictionary<string, object?> InvoiceBody(string? type = "Electronics", Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["type"] = type, ["customerName"] = "Marta Ruiz", ["customerEmail"] = "marta@correo.com", ["customerPhone"] = "829 555 0101",
            ["lines"] = new[] { Line("Cable HDMI", 2, 500m) }, ["discount"] = 0, ["travelFee"] = 0,
        };
        change?.Invoke(body);
        return body;
    }

    protected static async Task<JsonElement> NewDraft(OrdersApi api, Dictionary<string, object?>? body = null, string role = "Administrator")
    {
        var response = await Send(api, HttpMethod.Post, Invoices, body ?? InvoiceBody(), role);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Json(response);
    }

    protected static async Task<Guid> NewDraftId(OrdersApi api, Dictionary<string, object?>? body = null, string role = "Administrator") => (await NewDraft(api, body, role)).GetProperty("id").GetGuid();

    protected static async Task<JsonElement> Issue(OrdersApi api, Guid id, string role = "Administrator")
    {
        var response = await Send(api, HttpMethod.Post, $"{Invoices}/{id}/issue", role: role);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    /// <summary>Una factura de electrónicos ya emitida, de <paramref name="amount"/> pesos.</summary>
    protected static async Task<Guid> Issued(OrdersApi api, decimal amount = 1000m, Action<Dictionary<string, object?>>? change = null)
    {
        var id = await NewDraftId(api, InvoiceBody("Electronics", b => { b["lines"] = new[] { Line("Cable HDMI", 1, amount) }; change?.Invoke(b); }));
        await Issue(api, id);
        return id;
    }

    protected static Task<HttpResponseMessage> Pay(OrdersApi api, Guid id, decimal amount, string? method = "Cash")
        => Send(api, HttpMethod.Post, $"{Invoices}/{id}/payments", new { amount, method });

    protected static async Task<JsonElement> Get(OrdersApi api, Guid id, string role = "Administrator")
    {
        var response = await Send(api, HttpMethod.Get, $"{Invoices}/{id}", role: role);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    /// <summary>Una orden de reparación con su cita aprobada; con <paramref name="visitPaid"/>, el cobro de la visita (RD$1,420) ya registrado.</summary>
    protected static async Task<Guid> RepairOrder(OrdersApi api, bool visitPaid, string start = "08:00", string email = "ana@correo.com")
    {
        var response = await PostRepair(api.Client, Body(await KocomId(api.Client), await HoldId(api.Client, start), b => b["email"] = email));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await Json(response)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Post, $"/v1/panel/orders/{id}/appointment/approve")).StatusCode);
        if (visitPaid)
            Assert.Equal(HttpStatusCode.OK, (await Send(api, HttpMethod.Post, $"/v1/panel/orders/{id}/payments", new { amount = 1420, method = "Cash" })).StatusCode);
        return id;
    }

    protected static object[] FiveThousand => [Line("Mano de obra", 1, 3000m), Line("Fuente de poder", 1, 2000m)];

    protected static decimal Money(JsonElement invoice, string name) => invoice.GetProperty(name).GetDecimal();
}
