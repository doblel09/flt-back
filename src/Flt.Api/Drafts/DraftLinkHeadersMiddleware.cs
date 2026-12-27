namespace Flt.Api.Drafts;

/// <summary>
/// BOR-06: lo que sale de <c>/v1/drafts</c> no se guarda en ningún caché, no se manda como referer a otra página y no se indexa. Va en cada
/// respuesta, también en los errores: se ponen al empezar a responder, después de que el manejo de errores limpie la respuesta.
/// </summary>
public sealed class DraftLinkHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/v1/drafts"))
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.CacheControl = "no-store";
                headers["Referrer-Policy"] = "no-referrer";
                headers["X-Robots-Tag"] = "noindex, nofollow";
                return Task.CompletedTask;
            });
        }

        return next(context);
    }
}
