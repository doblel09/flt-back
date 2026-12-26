using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Bot;

/// <summary>
/// BOR-10: la descripción OpenAPI de las rutas del chatbot. Pública y de solo lectura: no trae secretos ni datos de nadie, solo el contrato; cada ruta que describe
/// sigue pidiendo la clave. No está bajo <c>/v1/bot</c> ni acepta la clave del chatbot, así que ninguna regla de 027 cambia.
/// </summary>
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class BotOpenApiController(BotOpenApiBuilder builder) : ControllerBase
{
    [HttpGet("openapi/bot.json")]
    public IActionResult Document() => Content(builder.Json, "application/json");
}
