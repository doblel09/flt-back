using Flt.Application.Auth;

namespace Flt.Api;

/// <summary>
/// 028.9 (END-04): cabeceras de seguridad en toda respuesta de la API, también las de error (4xx y 5xx) y las de límite (429).
/// Se ponen justo antes de enviar la respuesta, así ni un error ni un manejador que limpie la respuesta las pierde.
/// <c>Strict-Transport-Security</c> solo cuando la configuración declara HTTPS (<c>Auth:SecureCookies</c>): en HTTP local un HSTS
/// dejaría al navegador sin poder volver a entrar por HTTP.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, AuthOptions auth)
{
    /// <summary>Un año. Sin <c>includeSubDomains</c>: cada subdominio (web, API, almacenamiento) decide el suyo.</summary>
    public const string StrictTransportSecurity = "max-age=31536000";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var (http, https) = ((HttpContext, bool))state;
            var headers = http.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Frame-Options"] = "DENY";
            if (https) headers["Strict-Transport-Security"] = StrictTransportSecurity;
            return Task.CompletedTask;
        }, (context, auth.SecureCookies));

        return next(context);
    }
}
