using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Flt.Api.Bot;

/// <summary>
/// En <c>/v1/bot</c> la identidad es solo la de la clave (o ninguna): una cookie del panel no sirve ahí. Va antes del límite
/// de uso, que necesita saber si la clave es válida para contar por clave y conversación.
/// </summary>
public sealed class ChatbotKeyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(ChatbotKeyDefaults.RoutePrefix) && !HttpMethods.IsOptions(context.Request.Method))
        {
            var result = await context.AuthenticateAsync(ChatbotKeyDefaults.Scheme);
            context.User = result.Succeeded ? result.Principal! : new ClaimsPrincipal(new ClaimsIdentity());
        }

        await next(context);
    }
}
