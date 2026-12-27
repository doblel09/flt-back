namespace Flt.Application.Authorization;

/// <summary>Nombres de las políticas de autorización. Las rutas protegidas las usan con [Authorize(Policy = ...)].</summary>
public static class AuthorizationPolicies
{
    public const string CanAccessIntercom = nameof(CanAccessIntercom);
    public const string CanAccessElectronics = nameof(CanAccessElectronics);
    /// <summary>Quien tiene sesión en el panel con acceso a alguna área.</summary>
    public const string CanAccessPanel = nameof(CanAccessPanel);
    public const string RequireAdministrator = nameof(RequireAdministrator);
    /// <summary>Solo la clave del chatbot (esquema <c>ChatbotKey</c>): ninguna política del panel la acepta.</summary>
    public const string ChatbotOnly = nameof(ChatbotOnly);
}
