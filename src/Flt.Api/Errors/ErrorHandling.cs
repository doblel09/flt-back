using Flt.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Errors;

/// <summary>
/// BOT-07: toda respuesta de error trae un código fijo y un mensaje en español, nunca rastros internos.
/// Un servicio puede explicar su error con <see cref="ApiException"/>; lo inesperado es un 500 genérico y el detalle va al registro.
/// </summary>
public static class ErrorHandling
{
    public static IServiceCollection AddFltErrorHandling(this IServiceCollection services)
    {
        services.Configure<ApiBehaviorOptions>(o =>
        {
            // Sin el ProblemDetails de MVC para los errores vacíos (415, 404…): los explica UseStatusCodePages, con nuestro formato.
            o.SuppressMapClientErrors = true;
            o.InvalidModelStateResponseFactory = context =>
            {
                var fields = context.ModelState
                    .Where(e => e.Value?.Errors.Count > 0)
                    .Select(e => e.Key.TrimStart('$', '.'))
                    .Where(k => k.Length > 0)
                    .Distinct()
                    .ToArray();
                return new BadRequestObjectResult(new ErrorDto(ErrorCodes.InvalidRequest, "Revisa los datos enviados.", fields.Length == 0 ? null : new { fields }));
            };
        });
        return services;
    }

    public static IApplicationBuilder UseFltErrorHandling(this IApplicationBuilder app)
    {
        app.UseMiddleware<ErrorHandlingMiddleware>();

        // Los errores sin cuerpo (ruta que no existe, método o formato no admitidos) también se explican.
        app.UseStatusCodePages(async context =>
        {
            var response = context.HttpContext.Response;
            var (code, message) = response.StatusCode switch
            {
                StatusCodes.Status404NotFound => ("NO_ENCONTRADO", "No se encontró lo que buscas."),
                StatusCodes.Status405MethodNotAllowed => ("METODO_NO_PERMITIDO", "Esa acción no está disponible en esta dirección."),
                StatusCodes.Status415UnsupportedMediaType => ("FORMATO_NO_SOPORTADO", "El formato de los datos enviados no es compatible."),
                >= 500 => (ErrorCodes.InternalError, ErrorMiddlewareMessages.Internal),
                _ => (ErrorCodes.InvalidRequest, "No pudimos procesar esa solicitud."),
            };
            await response.WriteAsJsonAsync(new ErrorDto(code, message));
        });
        return app;
    }
}

internal static class ErrorMiddlewareMessages
{
    public const string Internal = "Algo salió mal de nuestro lado. Intenta de nuevo en unos minutos.";
}
