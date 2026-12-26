using System.Net.Http.Headers;
using System.Text;
using Flt.Application.Notices;
using Flt.Domain.Notices;

namespace Flt.Infrastructure.Notices;

/// <summary>
/// AVI-04, AVI-07: manda el aviso por POST a la única dirección configurada (<c>Notices:WebhookUrl</c>), con la firma en las cabeceras. No sigue redirecciones,
/// no guarda ni manda cookies, y nunca devuelve la dirección ni el texto de una excepción (puede traer el servidor): solo una categoría corta.
/// </summary>
public sealed class HttpWebhookSender(HttpClient client, NoticeOptions options) : IWebhookSender
{
    /// <summary>El cliente que usa la API: sin redirecciones ni cookies, con el tiempo máximo de espera de las opciones.</summary>
    public static HttpClient CreateClient(NoticeOptions options) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    { Timeout = TimeSpan.FromSeconds(Math.Clamp(options.RequestTimeoutSeconds, 1, 60)) };

    public async Task<WebhookResult> SendAsync(WebhookMessage message, CancellationToken cancellationToken)
    {
        if (!options.IsConfigured) return new WebhookResult(false, "Sin dirección configurada");

        using var request = new HttpRequestMessage(HttpMethod.Post, options.WebhookUrl) { Content = new StringContent(message.Body, Encoding.UTF8) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TryAddWithoutValidation(NoticeSignature.TimestampHeader, message.Timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation(NoticeSignature.SignatureHeader, message.Signature);
        request.Headers.TryAddWithoutValidation(NoticeSignature.NoticeIdHeader, message.NoticeId.ToString());
        request.Headers.UserAgent.ParseAdd("FLT-Notices/1");

        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return (int)response.StatusCode is >= 200 and < 300 ? new WebhookResult(true, null) : new WebhookResult(false, $"HTTP {(int)response.StatusCode}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebhookResult(false, "Sin respuesta (tiempo agotado)");
        }
        catch (HttpRequestException)
        {
            return new WebhookResult(false, "Sin conexión");
        }
    }
}
