using System.Security.Cryptography;
using System.Text;
using Flt.Api.RateLimiting;
using Flt.Application.Auth;
using Flt.Application.Visits;
using Microsoft.AspNetCore.WebUtilities;

namespace Flt.Api.Visits;

/// <summary>
/// TAR-09: la sesión del visitante es una cookie firmada, HttpOnly, de 24 h, con un identificador al azar que emite la API la primera
/// vez que hace falta (al primer cálculo). La firma (HMAC con la clave de firma de la API) evita que alguien invente identificadores.
/// La IP es la de LIM-03: CF-Connecting-IP solo si la conexión viene del túnel.
/// </summary>
public sealed class HttpVisitorContext(IHttpContextAccessor accessor, VisitorResolver visitors, AuthOptions auth) : IVisitorContext
{
    public const string CookieName = "flt_visitor";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private const string ItemKey = "flt.visitor-session";

    public string SessionId
    {
        get
        {
            var context = accessor.HttpContext;
            if (context is null) return "sin-peticion";
            if (context.Items[ItemKey] is string known) return known;

            var id = Verify(context.Request.Cookies[CookieName]);
            if (id is null)
            {
                id = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(18));
                context.Response.Cookies.Append(CookieName, $"{id}.{Sign(id)}", new CookieOptions
                {
                    HttpOnly = true,
                    Secure = auth.SecureCookies,
                    SameSite = SameSiteMode.Lax,
                    Path = "/",
                    MaxAge = Lifetime,
                    IsEssential = true,
                });
            }

            context.Items[ItemKey] = id;
            return id;
        }
    }

    public string Ip => accessor.HttpContext is { } context ? visitors.Resolve(context) : "desconocida";

    public bool IsStaff => accessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    private string? Verify(string? cookie)
    {
        var parts = cookie?.Split('.');
        if (parts is not { Length: 2 } || parts[0].Length == 0) return null;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[1]), Encoding.ASCII.GetBytes(Sign(parts[0]))) ? parts[0] : null;
    }

    private string Sign(string id)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(auth.SigningKey ?? ""));
        return WebEncoders.Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes("visitor:" + id)));
    }
}
