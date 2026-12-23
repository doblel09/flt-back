using Flt.Application.Authorization;
using Flt.Application.Availability;
using Flt.Application.Pickup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Lo que ve el cliente al elegir dónde recoger (TIE-01). Público, con el límite general. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/pickup-points")]
[AllowAnonymous]
public sealed class PublicPickupController(IPickupService pickup) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<PublicPickupPointDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await pickup.ListAvailableAsync(cancellationToken));

    [HttpGet("{id:guid}/hours")]
    [ProducesResponseType<PickupHoursDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Hours(Guid id, CancellationToken cancellationToken) => Ok(await pickup.GetHoursAsync(id, cancellationToken));
}

/// <summary>Los puntos de recogida: el administrador los crea y los cambia; el vendedor solo los lee, para elegir de cuál publica horas.</summary>
[ApiController]
[Route("v1/panel/pickup-points")]
public sealed class PickupPointsController(IPickupService pickup) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.CanAccessElectronics)]
    [ProducesResponseType<IReadOnlyList<PickupPointDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await pickup.ListAsync(cancellationToken));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
    [ProducesResponseType<PickupPointDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SavePickupPointRequest request, CancellationToken cancellationToken)
    {
        var point = await pickup.CreateAsync(request, cancellationToken);
        return Created($"v1/panel/pickup-points/{point.Id}", point);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
    [ProducesResponseType<PickupPointDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(Guid id, [FromBody] SavePickupPointRequest request, CancellationToken cancellationToken)
        => Ok(await pickup.UpdateAsync(id, request, cancellationToken));
}

/// <summary>Las horas de cada punto (DIS-03): el mismo contrato que la disponibilidad de intercomunicación. Vendedor y administrador.</summary>
[ApiController]
[Route("v1/panel/pickup-points/{id:guid}/availability")]
[Authorize(Policy = AuthorizationPolicies.CanAccessElectronics)]
public sealed class PickupAvailabilityController(IPickupService pickup) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AvailabilityDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Ok(await pickup.GetAvailabilityAsync(id, cancellationToken));

    [HttpPut]
    [ProducesResponseType<AvailabilityDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetDay(Guid id, [FromBody] SetDayRequest request, CancellationToken cancellationToken)
        => Ok(await pickup.SetDayAsync(id, request, cancellationToken));

    [HttpPut("range")]
    [ProducesResponseType<RangeResultDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ApplyRange(Guid id, [FromBody] ApplyRangeRequest request, CancellationToken cancellationToken)
        => Ok(await pickup.ApplyRangeAsync(id, request, cancellationToken));
}
