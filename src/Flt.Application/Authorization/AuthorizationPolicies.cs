namespace Flt.Application.Authorization;

/// <summary>Nombres de las políticas de autorización. Las rutas protegidas las usan con [Authorize(Policy = ...)].</summary>
public static class AuthorizationPolicies
{
    public const string CanAccessIntercom = nameof(CanAccessIntercom);
    public const string CanAccessElectronics = nameof(CanAccessElectronics);
    public const string RequireAdministrator = nameof(RequireAdministrator);
}
