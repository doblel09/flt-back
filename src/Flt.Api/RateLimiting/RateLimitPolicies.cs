namespace Flt.Api.RateLimiting;

/// <summary>Los nombres de las políticas de límite. Los valores están en <c>RateLimits</c> de la configuración.</summary>
public static class RateLimitPolicies
{
    /// <summary>Quien tiene sesión: se cuenta por cuenta (global).</summary>
    public const string Panel = "Panel";

    /// <summary>Quien no tiene sesión: se cuenta por visitante (global).</summary>
    public const string Public = "Public";

    public const string AuthAttempts = "AuthAttempts";
    public const string PasswordLink = "PasswordLink";
    public const string Orders = "Orders";
    public const string Chatbot = "Chatbot";

    /// <summary>Todo lo de una clave del chatbot, sumadas sus conversaciones (global).</summary>
    public const string ChatbotKey = "ChatbotKey";

    /// <summary>028.5: crear borradores desde el chatbot, por clave y conversación.</summary>
    public const string ChatbotDrafts = "ChatbotDrafts";

    /// <summary>028.9 (END-08): subir fotos sin sesión (`POST /v1/files`), por visitante.</summary>
    public const string Uploads = "Uploads";

    /// <summary>028.95 (APD-03): crear apartados de horas, por dirección real.</summary>
    public const string Holds = "Holds";

    /// <summary>028.5: abrir el enlace de un borrador, por visitante.</summary>
    public const string DraftLinks = "DraftLinks";
}
