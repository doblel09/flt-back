using Flt.Application.Authorization;
using Flt.Application.Availability;
using Flt.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>La disponibilidad de un área (DIS-01 a DIS-05). Sin reglas: las aplica el servicio.</summary>
public abstract class AvailabilityControllerBase(IAvailabilityService availability, Area area) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AvailabilityDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await availability.GetAsync(area, cancellationToken));

    [HttpPut]
    [ProducesResponseType<AvailabilityDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetDay([FromBody] SetDayRequest request, CancellationToken cancellationToken)
        => Ok(await availability.SetDayAsync(area, request, cancellationToken));

    [HttpPut("range")]
    [ProducesResponseType<RangeResultDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ApplyRange([FromBody] ApplyRangeRequest request, CancellationToken cancellationToken)
        => Ok(await availability.ApplyRangeAsync(area, request, cancellationToken));
}

/// <summary>Intercomunicación: técnico y administrador.</summary>
[ApiController]
[Route("v1/panel/availability/intercom")]
[Authorize(Policy = AuthorizationPolicies.CanAccessIntercom)]
public sealed class IntercomAvailabilityController(IAvailabilityService availability) : AvailabilityControllerBase(availability, Area.Intercom);

/// <summary>Electrónicos: vendedor y administrador.</summary>
[ApiController]
[Route("v1/panel/availability/electronics")]
[Authorize(Policy = AuthorizationPolicies.CanAccessElectronics)]
public sealed class ElectronicsAvailabilityController(IAvailabilityService availability) : AvailabilityControllerBase(availability, Area.Electronics);
