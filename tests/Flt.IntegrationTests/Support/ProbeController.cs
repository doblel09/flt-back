using System.ComponentModel.DataAnnotations;
using System.Net;
using Flt.Application.Audit;
using Flt.Application.Authorization;
using Flt.Api.RateLimiting;
using Flt.Application.Common;
using Flt.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// Rutas de ejemplo, solo del proyecto de pruebas, protegidas por las mismas políticas que usarán las reales
/// (reparaciones en el 012, facturas en el 015, tienda en el 025).
/// </summary>
[ApiController]
[Route("test")]
public sealed class ProbeController(FltDbContext db, IAuditService audit) : ControllerBase
{
    public sealed record Slot(string Start);

    public sealed class NameRequest
    {
        [Required]
        public string? Name { get; set; }
    }

    // --- límites (006) ---

    [HttpGet("open")]
    [AllowAnonymous]
    public IActionResult Open() => Ok();

    /// <summary>Como la ruta real de órdenes del 012: 5 por hora por visitante.</summary>
    [HttpPost("orders")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Orders)]
    public IActionResult Orders() => Ok();

    /// <summary>La política del chatbot sin clave: se cuenta por visitante (027). Con clave válida se cuenta por clave y conversación.</summary>
    [HttpPost("chatbot")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Chatbot)]
    public IActionResult Chatbot() => Ok();

    // --- errores (006) ---

    [HttpGet("boom")]
    [AllowAnonymous]
    public IActionResult Boom() => throw new InvalidOperationException("detalle-interno-secreto en la tabla Users");

    /// <summary>La hora elegida se ocupó: error con código fijo y otras horas (BOT-07; el real llega en el 010).</summary>
    [HttpPost("busy")]
    [AllowAnonymous]
    public IActionResult Busy() => throw new ApiException(HttpStatusCode.Conflict, "HORA_NO_DISPONIBLE",
        "Esa hora ya se ocupó. Elige otra.", new { alternativeSlots = new[] { new Slot("2026-03-10T14:00:00Z"), new Slot("2026-03-10T15:00:00Z") } });

    [HttpPost("validate")]
    [AllowAnonymous]
    public IActionResult Validate([FromBody] NameRequest request) => Ok(request.Name);

    // --- historial (006) ---

    /// <summary>Cambia la tarifa por kilómetro y lo deja en el historial; el real llega en el 007.</summary>
    [HttpPut("rate")]
    [Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
    public async Task<IActionResult> ChangeRate()
    {
        audit.Record("DistanceRate", "rate-1", "Updated", "12.50", "15.00");
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>El cambio falla después de registrarlo: no puede quedar en el historial un cambio que no ocurrió.</summary>
    [HttpPut("rate-fails")]
    [Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
    public IActionResult ChangeRateFails()
    {
        audit.Record("DistanceRate", "rate-1", "Updated", "12.50", "15.00");
        throw new InvalidOperationException("falló");
    }

    [HttpGet("intercom")]
    [Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
    public IActionResult Intercom() => Ok();

    [HttpGet("electronics")]
    [Authorize(Policy = AuthorizationPolicies.CanAccessElectronics)]
    public IActionResult Electronics() => Ok();

    [HttpGet("administrator")]
    [Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
    public IActionResult Administrator() => Ok();
}
