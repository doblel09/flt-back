using Flt.Api.Bot;
using Microsoft.AspNetCore.Mvc;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// Una ruta de escritura del chatbot, solo del proyecto de pruebas: las reales llegan con 028.5. Sirve para probar
/// que <c>X-Conversation-Id</c> es obligatorio donde se escribe.
/// </summary>
[ApiExplorerSettings(IgnoreApi = true)] // 028.5: no es parte del contrato del chatbot que publica /openapi/bot.json
public sealed class BotProbeController : BotControllerBase
{
    [HttpPost("test-write")]
    [RequireConversation]
    public IActionResult Write() => Ok();
}
