using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// Cliente HTTP con un jar de cookies manual: el navegador del usuario. Permite repetir una cookie vieja
/// (por ejemplo, un refresh token ya reemplazado) y ver las cabeceras Set-Cookie tal cual salen.
/// </summary>
public sealed class AuthClient(HttpClient http)
{
    public const string AccessCookie = "flt_access";
    public const string RefreshCookie = "flt_refresh";
    public const string PendingCookie = "flt_pending";

    public Dictionary<string, string> Cookies { get; } = [];

    /// <summary>Las cabeceras Set-Cookie de la última respuesta, sin tocar.</summary>
    public IReadOnlyList<string> LastSetCookies { get; private set; } = [];

    public bool Has(string cookie) => Cookies.ContainsKey(cookie);

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (Cookies.Count > 0)
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));

        var response = await http.SendAsync(request);

        LastSetCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToList() : [];
        foreach (var header in SetCookieHeaderValue.ParseList(LastSetCookies.ToList()))
        {
            var name = header.Name.Value!;
            var expired = header.Expires is { } e && e <= DateTimeOffset.UtcNow;
            if (expired || header.MaxAge == TimeSpan.Zero || string.IsNullOrEmpty(header.Value.Value))
                Cookies.Remove(name);
            else
                Cookies[name] = header.Value.Value!;
        }
        return response;
    }

    public Task<HttpResponseMessage> PostAsync(string url, object? body = null) => SendAsync(HttpMethod.Post, url, body);

    public Task<HttpResponseMessage> GetAsync(string url) => SendAsync(HttpMethod.Get, url);

    public Task<HttpResponseMessage> PutAsync(string url, object? body = null) => SendAsync(HttpMethod.Put, url, body);

    public Task<HttpResponseMessage> DeleteAsync(string url) => SendAsync(HttpMethod.Delete, url);

    public static async Task<JsonElement> Json(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>();

    public static async Task<string> ErrorCode(HttpResponseMessage response)
        => (await Json(response)).GetProperty("code").GetString()!;
}
