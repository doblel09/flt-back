namespace Flt.Application.RateLimiting;

/// <summary>Cuántas peticiones se aceptan en una ventana de tiempo.</summary>
public sealed class RateLimitRule
{
    public int PermitLimit { get; set; }
    public int WindowSeconds { get; set; }

    public TimeSpan Window => TimeSpan.FromSeconds(WindowSeconds);
}

/// <summary>
/// Los límites de uso (LIM-04): están en la configuración del servidor, no en el código. Cambiar uno y reiniciar basta.
/// Panel se cuenta por cuenta; Public, AuthAttempts, PasswordLink y Orders, por visitante; Chatbot, por clave y conversación; ChatbotKey, por clave (027).
/// </summary>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimits";

    public RateLimitRule Panel { get; set; } = new() { PermitLimit = 300, WindowSeconds = 60 };
    public RateLimitRule Public { get; set; } = new() { PermitLimit = 120, WindowSeconds = 60 };
    public RateLimitRule AuthAttempts { get; set; } = new() { PermitLimit = 20, WindowSeconds = 60 };
    public RateLimitRule PasswordLink { get; set; } = new() { PermitLimit = 5, WindowSeconds = 3600 };
    public RateLimitRule Orders { get; set; } = new() { PermitLimit = 5, WindowSeconds = 3600 };
    public RateLimitRule Chatbot { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>Todo lo que hace una clave del chatbot, sumadas todas sus conversaciones (027).</summary>
    public RateLimitRule ChatbotKey { get; set; } = new() { PermitLimit = 600, WindowSeconds = 60 };

    /// <summary>028.5 (BOR-08): cuántos borradores puede crear una conversación del chatbot en una hora, además del máximo de abiertos. Por clave y conversación.</summary>
    public RateLimitRule ChatbotDrafts { get; set; } = new() { PermitLimit = 10, WindowSeconds = 3600 };

    /// <summary>028.5 (BOR-06): consultas del enlace privado de un borrador, por visitante, para que un código no se adivine a base de intentos.</summary>
    public RateLimitRule DraftLinks { get; set; } = new() { PermitLimit = 30, WindowSeconds = 60 };

    /// <summary>028.9 (END-08): subidas anónimas de fotos (`POST /v1/files`), por visitante. El panel y el chatbot no cuentan aquí.</summary>
    public RateLimitRule Uploads { get; set; } = new() { PermitLimit = 10, WindowSeconds = 3600 };

    /// <summary>028.95 (APD-03): crear apartados (`POST /v1/visits/holds`), por dirección real. Frena el ciclo de liberar y volver a apartar.</summary>
    public RateLimitRule Holds { get; set; } = new() { PermitLimit = 20, WindowSeconds = 3600 };

    /// <summary>028.95 (APD-01): apartados vigentes por área y dirección real, aunque se cambie o se borre la cookie. Se suma al tope de 2 por sesión de 028.9.</summary>
    public int HoldsPerAddress { get; set; } = 6;

    /// <summary>
    /// Direcciones (o redes, como 10.0.0.0/8) desde las que llega el túnel de Cloudflare. Solo de ahí se acepta
    /// CF-Connecting-IP (LIM-03). Cada valor puede traer varias separadas por coma. Sin valor por omisión: sin configurarlo, ninguna dirección declarada se acepta.
    /// No lleva valor inicial porque la configuración amplía los arreglos en lugar de reemplazarlos.
    /// </summary>
    public string[]? TrustedProxies { get; set; }
}
