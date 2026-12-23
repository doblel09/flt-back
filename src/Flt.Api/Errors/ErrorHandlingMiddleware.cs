using Flt.Application.Common;

namespace Flt.Api.Errors;

public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Quien preguntó ya se fue: no hay a quién responder.
        }
        catch (ApiException e)
        {
            logger.LogInformation("Error explicado al cliente: {Code} ({Status}).", e.Code, (int)e.Status);
            await Write(context, (int)e.Status, new ErrorDto(e.Code, e.Message, e.Details));
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            // IMG-03: el servidor corta lo que pasa del límite sin leerlo completo.
            await Write(context, StatusCodes.Status413PayloadTooLarge, new ErrorDto(ErrorCodes.FileTooLarge, "La foto pesa demasiado. Elige una más liviana (hasta 10 MB)."));
        }
        catch (Exception e)
        {
            logger.LogError(e, "Falló la petición {Method} {Path}.", context.Request.Method, context.Request.Path.Value);
            await Write(context, StatusCodes.Status500InternalServerError, new ErrorDto(ErrorCodes.InternalError, ErrorMiddlewareMessages.Internal));
        }
    }

    private static async Task Write(HttpContext context, int status, ErrorDto error)
    {
        if (context.Response.HasStarted)
        {
            context.Abort(); // ya salió parte de la respuesta: no se puede cambiar
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(error);
    }
}
