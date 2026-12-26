using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flt.Application.Drafts;
using Flt.Domain.Drafts;
using Flt.Domain.Files;
using Flt.IntegrationTests.Orders;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Drafts;

/// <summary>
/// Lo común de las pruebas de borradores del chatbot (028.5). Hoy es martes 10 de marzo de 2026, 11:00 en Santo Domingo; mañana (miércoles 11)
/// hay horas de 08:00 a 17:00 en intercomunicación y en cada punto de recogida. El servicio de rutas mide 8.4 km. Nunca se usa un modelo real.
/// </summary>
public abstract class DraftTestBase : StoreTestBase
{
    protected const string Conversation = "conversacion-7f3a9c";

    /// <summary>La API con los límites de órdenes muy altos: estas pruebas ordenan y abren enlaces muchas veces.</summary>
    protected static Task<OrdersApi> CreateDrafts(Action<Dictionary<string, string?>>? configure = null, Action<IServiceCollection>? configureServices = null)
        => CreateOrders(s =>
        {
            s["RateLimits:Orders:PermitLimit"] = "1000";
            s["RateLimits:DraftLinks:PermitLimit"] = "1000";
            s["RateLimits:ChatbotDrafts:PermitLimit"] = "1000";
            configure?.Invoke(s);
        }, configureServices);

    /// <summary>Una clave del chatbot creada como administrador; devuelve su secreto.</summary>
    protected static async Task<string> NewKey(OrdersApi api, string name = "n8n")
    {
        var response = await AsAdministrator(api, HttpMethod.Post, "/v1/panel/api-keys", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("secret").GetString()!;
    }

    protected static Task<HttpResponseMessage> Bot(OrdersApi api, HttpMethod method, string url, string? key, object? body = null, string? conversation = Conversation, string? ip = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (key is not null) request.Headers.Add("X-Api-Key", key);
        if (conversation is not null) request.Headers.Add("X-Conversation-Id", conversation);
        if (ip is not null) request.Headers.Add(TestRemoteAddressFilter.Header, ip);
        if (body is not null) request.Content = JsonContent.Create(body);
        return api.Client.SendAsync(request);
    }

    protected static Task<HttpResponseMessage> PostDraft(OrdersApi api, string type, object body, string? key, string? conversation = Conversation)
        => Bot(api, HttpMethod.Post, $"/v1/bot/drafts/{type}", key, body, conversation);

    protected static Dictionary<string, object?> RepairDraftBody(Guid brandId, string idempotencyKey = "conv-1-1", Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["idempotencyKey"] = idempotencyKey, ["brandId"] = brandId, ["model"] = "KS-100", ["symptoms"] = new[] { "NoRing", "NoAudio" },
            ["description"] = "El timbre no suena desde la lluvia",
        };
        change?.Invoke(body);
        return body;
    }

    protected static Dictionary<string, object?> InstallationDraftBody(object[] items, string idempotencyKey = "conv-1-1", Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?> { ["idempotencyKey"] = idempotencyKey, ["items"] = items };
        change?.Invoke(body);
        return body;
    }

    protected static Dictionary<string, object?> ElectronicsDraftBody(Guid point, object[] items, string idempotencyKey = "conv-1-1", Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?> { ["idempotencyKey"] = idempotencyKey, ["pickupPointId"] = point, ["items"] = items };
        change?.Invoke(body);
        return body;
    }

    protected sealed record Draft(Guid Id, string Code, string Link, JsonElement Body);

    /// <summary>Crea un borrador con la clave y espera 201; el código sale del enlace.</summary>
    protected static async Task<Draft> CreateDraft(OrdersApi api, string type, object body, string key, string? conversation = Conversation)
    {
        var response = await PostDraft(api, type, body, key, conversation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await Json(response);
        var link = json.GetProperty("link").GetString()!;
        Assert.StartsWith("https://www.flt.example/completar/", link);
        return new Draft(json.GetProperty("id").GetGuid(), link["https://www.flt.example/completar/".Length..], link, json);
    }

    protected static Task<HttpResponseMessage> OpenLink(OrdersApi api, string code, string? ip = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/drafts/{code}");
        if (ip is not null) request.Headers.Add(TestRemoteAddressFilter.Header, ip);
        return api.Client.SendAsync(request);
    }

    protected static Task<HttpResponseMessage> CompleteLink(OrdersApi api, string code, object body) => api.Client.PostAsJsonAsync($"/v1/drafts/{code}/complete", body);

    /// <summary>Lo que escribe el cliente en el enlace de una reparación o una instalación.</summary>
    protected static Dictionary<string, object?> CompleteBody(Guid? holdId, Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = "Ana Pérez", ["phone"] = "809 555 0100", ["email"] = "ana@correo.com", ["paymentMethod"] = "Cash", ["acceptedTerms"] = true,
            ["propertyType"] = "House", ["address"] = "Calle Duarte 12, Los Mameyes", ["city"] = "Santo Domingo Este", ["reference"] = "Casa azul",
            ["latitude"] = 18.4861, ["longitude"] = -69.8312, ["holdId"] = holdId,
        };
        change?.Invoke(body);
        return body;
    }

    /// <summary>Lo que escribe el cliente en el enlace de electrónicos: la hora de recogida en el punto del borrador.</summary>
    protected static Dictionary<string, object?> CompleteStoreBody(string start = "10:00", Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = "Ana Pérez", ["phone"] = "809 555 0100", ["email"] = "ana@correo.com", ["paymentMethod"] = "Cash", ["acceptedTerms"] = true,
            ["date"] = Tomorrow.ToString("yyyy-MM-dd"), ["start"] = start,
        };
        change?.Invoke(body);
        return body;
    }

    protected static Task<OrderDraft> DraftOf(OrdersApi api, Guid id) => Query(api, db => db.OrderDrafts.AsNoTracking().SingleAsync(d => d.Id == id));

    protected static Task<int> DraftCount(OrdersApi api) => Query(api, db => db.OrderDrafts.CountAsync());

    /// <summary>Sube una foto con la clave del chatbot y devuelve el id del archivo.</summary>
    protected static async Task<Guid> UploadBotPhoto(OrdersApi api, string key, string? conversation = Conversation)
    {
        var response = await TryUploadBotPhoto(api, key, conversation);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("id").GetGuid();
    }

    /// <summary>Sube una foto con la clave del chatbot y devuelve la respuesta tal cual (puede ser un rechazo).</summary>
    protected static async Task<HttpResponseMessage> TryUploadBotPhoto(OrdersApi api, string key, string? conversation = Conversation)
    {
        using var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        part.Headers.ContentType = new("image/png");
        form.Add(part, "file", "foto.png");
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/bot/files") { Content = form };
        request.Headers.Add("X-Api-Key", key);
        if (conversation is not null) request.Headers.Add("X-Conversation-Id", conversation);
        return await api.Client.SendAsync(request);
    }

    protected static async Task<string> ErrorCode(HttpResponseMessage response) => (await Json(response)).GetProperty("code").GetString()!;

    /// <summary>Una hora de mañana apartada por el cliente en el enlace (como en la web), con la duración de lo que lleva el borrador.</summary>
    protected static Task<Guid> HoldTomorrow(OrdersApi api, object[]? items = null, string start = "08:00") => items is null ? HoldId(api.Client, start) : HoldFor(api.Client, items, start);

    protected static Task<int> FileCount(OrdersApi api, string ownerKind, Guid ownerId)
        => Query(api, db => db.Files.CountAsync(f => f.OwnerKind == ownerKind && f.OwnerId == ownerId));

    protected static async Task<string[]> FieldsOf(HttpResponseMessage response)
        => (await Json(response)).GetProperty("data").GetProperty("fields").EnumerateArray().Select(f => f.GetString()!).ToArray();

    protected static void AdvanceClock(OrdersApi api, TimeSpan time) => api.Factory.Clock.Advance(time);

    protected static async Task<int> Purge(OrdersApi api)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOrderDraftService>().ExpireAndPurgeAsync(CancellationToken.None);
    }
}
