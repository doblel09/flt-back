using Flt.Application.Agenda;
using Flt.Application.Authorization;
using Flt.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Las horas que ve el cliente y su apartado (CIT-01 a CIT-05). Públicas; sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/visits")]
[AllowAnonymous]
public sealed class VisitSlotsController(IAgendaService agenda) : ControllerBase
{
    // Por ahora solo hay visitas de intercomunicación; las de electrónicos son recogidas (025).
    [HttpPost("slots")]
    [ProducesResponseType<SlotsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Slots([FromBody] FindSlotsRequest request, CancellationToken cancellationToken)
        => Ok(await agenda.FindSlotsAsync(Area.Intercom, request, cancellationToken));

    [HttpPost("holds")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(Flt.Api.RateLimiting.RateLimitPolicies.Holds)] // 028.95: 20 por hora por dirección
    [ProducesResponseType<HoldDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Hold([FromBody] HoldSlotRequest request, CancellationToken cancellationToken)
        => Ok(await agenda.HoldAsync(Area.Intercom, request, cancellationToken));

    [HttpDelete("holds/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Release(Guid id, CancellationToken cancellationToken)
    {
        await agenda.ReleaseHoldAsync(id, cancellationToken);
        return NoContent();
    }
}

/// <summary>La agenda del panel (diseño panel-agenda): la semana de cada área.</summary>
public abstract class AgendaControllerBase(IAgendaService agenda, Area area) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AgendaDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] string? from, CancellationToken cancellationToken)
        => Ok(await agenda.GetAgendaAsync(area, from, cancellationToken));
}

[ApiController]
[Route("v1/panel/agenda/intercom")]
[Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
public sealed class IntercomAgendaController(IAgendaService agenda) : AgendaControllerBase(agenda, Area.Intercom);

[ApiController]
[Route("v1/panel/agenda/electronics")]
[Authorize(Policy = AuthorizationPolicies.CanAccessElectronics)]
public sealed class ElectronicsAgendaController(IAgendaService agenda) : AgendaControllerBase(agenda, Area.Electronics);
