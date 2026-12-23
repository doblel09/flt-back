using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// Esquema de autenticación solo para pruebas (el inicio de sesión real llega con el requerimiento 003).
/// El rol llega en la cabecera X-Test-Role; sin cabecera, nadie ha iniciado sesión.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string RoleHeader = "X-Test-Role";

    /// <summary>Opcional: el identificador de la cuenta, para que dos peticiones sean de la misma persona.</summary>
    public const string UserHeader = "X-Test-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(RoleHeader, out var role))
            return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Request.Headers.TryGetValue(UserHeader, out var user) ? user.ToString() : Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, role.ToString())],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
