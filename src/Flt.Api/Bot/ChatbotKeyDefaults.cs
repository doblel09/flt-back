using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Flt.Api.Bot;

/// <summary>Nombres del esquema de la clave del chatbot (027): esquema, cabeceras y datos que lleva la identidad.</summary>
public static partial class ChatbotKeyDefaults
{
    public const string Scheme = "ChatbotKey";
    public const string KeyHeader = "X-Api-Key";
    public const string ConversationHeader = "X-Conversation-Id";
    public const int MaxConversationLength = 100;

    /// <summary>Lo único que abre la clave: rutas bajo este prefijo.</summary>
    public const string RoutePrefix = "/v1/bot";

    public const string ApiKeyIdClaim = "flt:api_key_id";
    public const string ApiKeyNameClaim = "flt:api_key_name";
    public const string ScopeClaim = "flt:api_key_scope";
    public const string ConversationClaim = "flt:conversation_id";

    /// <summary>1 a 100 letras, números, guion y guion bajo.</summary>
    public static bool IsValidConversationId(string? value) => value is not null && ConversationPattern().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,100}$")]
    private static partial Regex ConversationPattern();

    /// <summary>El id de la clave si la petición llegó con una clave del chatbot válida; la cuenta del panel nunca lo tiene.</summary>
    public static bool TryGetApiKeyId(ClaimsPrincipal? user, out Guid id)
    {
        id = default;
        return user?.Identity is { IsAuthenticated: true, AuthenticationType: Scheme }
               && Guid.TryParse(user.FindFirstValue(ApiKeyIdClaim), out id);
    }
}
