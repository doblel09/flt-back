using Flt.Application.Auth;

namespace Flt.Api.Auth;

/// <summary>
/// Las tres cookies del inicio de sesión: HttpOnly (el JavaScript del front no las ve), Secure y SameSite=Lax.
/// El token de acceso va a toda la API; el refresh y el paso intermedio, solo a las rutas de /v1/auth.
/// </summary>
public sealed class AuthCookies(AuthOptions options)
{
    public const string Access = "flt_access";
    public const string Refresh = "flt_refresh";
    public const string Pending = "flt_pending";

    private const string AuthPath = "/v1/auth";

    public void SetSession(HttpResponse response, SessionTokens tokens, DateTimeOffset now)
    {
        Append(response, Access, tokens.Access.Value, "/", tokens.Access.ExpiresAt - now);
        Append(response, Refresh, tokens.Refresh.Value, AuthPath, tokens.Refresh.ExpiresAt - now);
        Delete(response, Pending, AuthPath);
    }

    public void SetPending(HttpResponse response, IssuedToken pending, DateTimeOffset now)
        => Append(response, Pending, pending.Value, AuthPath, pending.ExpiresAt - now);

    public void ClearSession(HttpResponse response)
    {
        Delete(response, Access, "/");
        Delete(response, Refresh, AuthPath);
    }

    public void ClearAll(HttpResponse response)
    {
        ClearSession(response);
        Delete(response, Pending, AuthPath);
    }

    private void Append(HttpResponse response, string name, string value, string path, TimeSpan maxAge)
        => response.Cookies.Append(name, value, Options(path, maxAge));

    private void Delete(HttpResponse response, string name, string path)
        => response.Cookies.Delete(name, Options(path, null));

    private CookieOptions Options(string path, TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = options.SecureCookies,
        SameSite = SameSiteMode.Lax,
        Path = path,
        MaxAge = maxAge,
        IsEssential = true,
    };
}
