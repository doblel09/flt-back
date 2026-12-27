using Flt.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Flt.Api.Authorization;

/// <summary>401 y 403 con el mismo formato de error que el resto de la API: código fijo y mensaje en español.</summary>
public sealed class JsonAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        if (result.Challenged)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            // Sin clave, inventada o con una letra cambiada: siempre el mismo mensaje, sin pistas (BOT-02).
            if (policy.AuthenticationSchemes.Contains(Flt.Api.Bot.ChatbotKeyDefaults.Scheme))
            {
                await context.Response.WriteAsJsonAsync(new ErrorDto(ErrorCodes.InvalidApiKey, "La clave del chatbot no es válida."));
                return;
            }

            await context.Response.WriteAsJsonAsync(new ErrorDto(ErrorCodes.NotAuthenticated, "Debes iniciar sesión para continuar."));
            return;
        }

        if (result.Forbidden)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ErrorDto(ErrorCodes.AccessDenied, "No tienes permiso para esta acción."));
            return;
        }

        await _default.HandleAsync(next, context, policy, result);
    }
}
