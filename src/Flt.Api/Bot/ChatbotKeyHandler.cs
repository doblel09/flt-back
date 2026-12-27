using System.Security.Claims;
using System.Text.Encodings.Web;
using Flt.Application.Chatbot;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Flt.Api.Bot;

/// <summary>
/// El esquema <c>ChatbotKey</c> (BOT-02): lee <c>X-Api-Key</c> y busca su huella en la base en cada petición, sin caché,
/// así que anularla corta al chatbot en la siguiente. Solo vale en <c>/v1/bot</c>. La identidad no lleva rol ni
/// <see cref="ClaimTypes.NameIdentifier"/>: nada del panel ni de las rutas con cuenta la acepta. Sin clave, con una inventada o con
/// una letra cambiada el resultado es el mismo: sin identidad. <c>X-Conversation-Id</c> solo se lee si la clave es válida.
/// </summary>
public sealed class ChatbotKeyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string CacheItem = "flt.chatbotkey.result";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Path.StartsWithSegments(ChatbotKeyDefaults.RoutePrefix))
            return AuthenticateResult.NoResult();

        // El límite de uso y la autorización preguntan por la misma clave en la misma petición: se busca una sola vez.
        if (Context.Items[CacheItem] is AuthenticateResult cached)
            return cached;

        var result = await AuthenticateKeyAsync();
        Context.Items[CacheItem] = result;
        return result;
    }

    private async Task<AuthenticateResult> AuthenticateKeyAsync()
    {
        var secret = Request.Headers[ChatbotKeyDefaults.KeyHeader].ToString();
        if (secret.Length == 0)
            return AuthenticateResult.NoResult();

        var key = await Context.RequestServices.GetRequiredService<IApiKeyService>().ValidateAsync(secret, Context.RequestAborted);
        if (key is null)
            return AuthenticateResult.NoResult();

        var claims = new List<Claim>
        {
            new(ChatbotKeyDefaults.ApiKeyIdClaim, key.Id.ToString()),
            new(ChatbotKeyDefaults.ApiKeyNameClaim, key.Name),
            new(ChatbotKeyDefaults.ScopeClaim, "Chatbot"),
        };

        var conversation = Request.Headers[ChatbotKeyDefaults.ConversationHeader].ToString();
        if (ChatbotKeyDefaults.IsValidConversationId(conversation))
            claims.Add(new Claim(ChatbotKeyDefaults.ConversationClaim, conversation));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, ChatbotKeyDefaults.Scheme));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, ChatbotKeyDefaults.Scheme));
    }
}
