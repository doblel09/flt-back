using System.Security.Claims;
using Flt.Application.Chatbot;
using Flt.Application.Common;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Bot;

/// <summary>Lo que el chatbot puede hacer con su clave. Hoy solo comprobar que sus credenciales sirven.</summary>
public sealed class BotController(IClock clock) : BotControllerBase
{
    /// <summary>Para n8n y para las pruebas: el nombre de la clave y la hora del servidor, sin datos del negocio.</summary>
    [HttpGet("ping")]
    [ProducesResponseType<BotPingDto>(StatusCodes.Status200OK)]
    public IActionResult Ping() => Ok(new BotPingDto(User.FindFirstValue(ChatbotKeyDefaults.ApiKeyNameClaim) ?? "", clock.UtcNow));
}
