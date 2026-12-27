using System.Net;
using Flt.Domain.Chatbot;
using Flt.Infrastructure.Persistence;
using Flt.IntegrationTests.Settings;
using Flt.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace Flt.IntegrationTests.Chatbot;

/// <summary>Lo común de las pruebas de la clave del chatbot (027).</summary>
public abstract class ChatbotTestBase : SettingsTestBase
{
    protected const string Keys = "/v1/panel/api-keys";

    /// <summary>Crea una clave como administrador y devuelve su secreto.</summary>
    protected static async Task<string> CreateKey(HttpClient client, string name = "n8n")
    {
        using var response = await AsAdmin(client, HttpMethod.Post, Keys, new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Json(response)).GetProperty("secret").GetString()!;
    }

    protected static async Task<Guid> KeyId(ApiFactory factory, string secret)
        => (await Read(factory, db => db.ApiKeys.AsNoTracking().SingleAsync(k => k.KeyHash == ApiKey.ComputeHash(secret)))).Id;

    protected static Task<HttpResponseMessage> Bot(HttpClient client, HttpMethod method, string url, string? key, string? conversation = null, string? ip = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (key is not null) request.Headers.Add("X-Api-Key", key);
        if (conversation is not null) request.Headers.Add("X-Conversation-Id", conversation);
        if (ip is not null) request.Headers.Add(TestRemoteAddressFilter.Header, ip);
        return client.SendAsync(request);
    }

    protected static Task<HttpResponseMessage> Ping(HttpClient client, string? key, string? conversation = null, string? ip = null)
        => Bot(client, HttpMethod.Get, "/v1/bot/ping", key, conversation, ip);

    protected static string ChangeOneLetter(string secret) => secret[..^1] + (secret[^1] == 'a' ? 'b' : 'a');
}
