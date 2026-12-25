using Flt.Api.RateLimiting;
using Flt.Application.Orders;
using Flt.Domain.Orders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.Controllers;

/// <summary>La solicitud de reparación (REP-01). Sin reglas: las aplica el servicio.</summary>
[ApiController]
public sealed class RepairsController(IRepairService repairs) : ControllerBase
{
    [HttpPost("v1/repairs")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Orders)]
    [ProducesResponseType<OrderCreatedDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CreateRepairRequest request, CancellationToken cancellationToken)
    {
        // BOT-09: el canal lo decide el servidor, no una cabecera. Las rutas públicas son siempre de la web.
        var created = await repairs.CreateAsync(request, OrderChannel.Web, cancellationToken);
        return Created($"/v1/orders/{created.Id}", created);
    }
}
