using Flt.Application.Orders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>El seguimiento de una orden con su enlace privado (SEG-01). Sin reglas: las aplica el servicio.</summary>
[ApiController]
public sealed class TrackingController(ITrackingService tracking) : ControllerBase
{
    [HttpGet("v1/tracking/{code}")]
    [AllowAnonymous]
    [ProducesResponseType<TrackingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string code, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store"; // es privado: nada de cachés compartidas
        return Ok(await tracking.GetAsync(code, cancellationToken));
    }
}
