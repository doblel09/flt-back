using Flt.Application.Common;
using Flt.Application.Health;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("v1/health")]
public sealed class HealthController(IHealthService health) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<HealthDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorDto>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var result = await health.GetAsync(cancellationToken);
        if (result.IsHealthy)
            return Ok(result.Health);

        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            new ErrorDto(ErrorCodes.DatabaseUnavailable, "El servicio no está disponible por ahora. Intenta de nuevo en unos minutos."));
    }
}
