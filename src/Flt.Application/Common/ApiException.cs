using System.Net;

namespace Flt.Application.Common;

/// <summary>
/// Un error que se le explica al cliente: estado HTTP, código fijo, mensaje en español y, si ayuda, datos
/// (por ejemplo, otras horas libres cuando la elegida se ocupó). El manejo central lo convierte en <see cref="ErrorDto"/>.
/// </summary>
public sealed class ApiException(HttpStatusCode status, string code, string message, object? data = null) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
    public string Code { get; } = code;
    public object? Details { get; } = data;
}
