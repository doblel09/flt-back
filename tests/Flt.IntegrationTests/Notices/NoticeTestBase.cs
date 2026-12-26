using System.Collections.Concurrent;
using System.Net;
using Flt.Application.Notices;
using Flt.Domain.Notices;
using Flt.IntegrationTests.Drafts;
using Flt.IntegrationTests.Passwords;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Flt.IntegrationTests.Notices;

/// <summary>
/// Lo común de las pruebas del aviso de orden completada (028.6). El receptor es siempre simulado: un <see cref="IWebhookSender"/> falso o un servidor local
/// en 127.0.0.1; nunca n8n ni WhatsApp. Hoy es martes 10 de marzo de 2026, 11:00 en Santo Domingo.
/// </summary>
public abstract class NoticeTestBase : DraftTestBase
{
    protected const string WebhookUrl = "https://n8n.example.test/webhook/flt-orden-secreta";
    protected const string Secret = "secreto-de-pruebas-0123456789-abcdef";

    /// <summary>Un receptor falso: guarda lo que le llega y responde lo que la prueba decida.</summary>
    protected sealed class FakeReceiver : IWebhookSender
    {
        public ConcurrentQueue<WebhookMessage> Received { get; } = new();

        /// <summary>Qué responde a cada envío; por omisión, éxito.</summary>
        public Func<WebhookMessage, WebhookResult> Respond { get; set; } = _ => new WebhookResult(true, null);

        public Task<WebhookResult> SendAsync(WebhookMessage message, CancellationToken cancellationToken)
        {
            Received.Enqueue(message);
            return Task.FromResult(Respond(message));
        }
    }

    /// <summary>Con la dirección y el secreto configurados (a menos que <paramref name="configured"/> sea false) y el receptor falso en lugar del envío real.</summary>
    protected static Task<OrdersApi> CreateNotices(FakeReceiver? receiver = null, bool configured = true, Action<Dictionary<string, string?>>? configure = null, CapturingLoggerProvider? logs = null)
        => CreateDrafts(s =>
        {
            if (configured)
            {
                s["Notices:WebhookUrl"] = WebhookUrl;
                s["Notices:SigningSecret"] = Secret;
            }

            configure?.Invoke(s);
        }, services =>
        {
            if (receiver is not null)
            {
                services.RemoveAll<IWebhookSender>();
                services.AddSingleton<IWebhookSender>(receiver);
            }

            if (logs is not null) services.AddLogging(b => b.AddProvider(logs));
        });

    protected sealed record Completed(Guid OrderId, Guid DraftId, string Code, string Number, string TrackingCode);

    /// <summary>Un borrador de electrónicos completado: la orden nace con la hora de recogida de mañana a las 10:00 (14:00 UTC).</summary>
    protected static async Task<Completed> CompleteElectronics(OrdersApi api, string key, string idempotencyKey = "k-1", string conversation = Conversation)
    {
        var point = await NewPoint(api, capacity: 10);
        var phone = await NewElectronic(api, price: 18500m, stock: 50);
        var draft = await CreateDraft(api, "electronics", ElectronicsDraftBody(point, [Item(phone)], idempotencyKey), key, conversation);
        return await Finish(api, draft, CompleteStoreBody());
    }

    /// <summary>Un borrador de instalación completado con una hora de mañana a las 08:00.</summary>
    protected static async Task<Completed> CompleteInstallation(OrdersApi api, string key, string idempotencyKey = "k-1", string start = "08:00")
    {
        var intercom = await NewProduct(api, stock: 20);
        var draft = await CreateDraft(api, "installation", InstallationDraftBody([Item(intercom)], idempotencyKey), key);
        return await Finish(api, draft, CompleteBody(await HoldTomorrow(api, [Item(intercom)], start)));
    }

    protected static async Task<Completed> CompleteRepair(OrdersApi api, string key, string idempotencyKey = "k-1")
    {
        var draft = await CreateDraft(api, "repair", RepairDraftBody(await KocomId(api.Client), idempotencyKey), key);
        return await Finish(api, draft, CompleteBody(await HoldTomorrow(api)));
    }

    protected static async Task<Completed> Finish(OrdersApi api, Draft draft, object body)
    {
        var response = await CompleteLink(api, draft.Code, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await Json(response);
        return new Completed(json.GetProperty("orderId").GetGuid(), draft.Id, draft.Code, json.GetProperty("number").GetString()!, json.GetProperty("trackingCode").GetString()!);
    }

    protected static Task<List<OrderNotice>> AllNotices(OrdersApi api) => Query(api, db => db.OrderNotices.AsNoTracking().OrderBy(n => n.CreatedAtUtc).ToListAsync());

    protected static Task<OrderNotice> NoticeOf(OrdersApi api, Guid orderId) => Query(api, db => db.OrderNotices.AsNoTracking().SingleAsync(n => n.OrderId == orderId));

    /// <summary>Una vuelta de la tarea de fondo (apagada en las pruebas): envía lo que ya toca.</summary>
    protected static async Task<int> RunSender(OrdersApi api)
    {
        using var scope = api.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOrderNoticeService>().SendDueAsync(CancellationToken.None);
    }

    /// <summary>Un pedido normal de la web (sin borrador): una orden de equipos.</summary>
    protected static async Task PlaceWebOrder(OrdersApi api, string start = "08:00")
    {
        var intercom = await NewProduct(api, stock: 20);
        await PlaceOrder(api, [Item(intercom)], start);
    }

    protected static Task<HttpResponseMessage> GetNotice(OrdersApi api, Guid orderId, string? role = "Administrator")
        => api.Client.SendAsync(Request(HttpMethod.Get, $"/v1/panel/orders/{orderId}/notice", role));
}
