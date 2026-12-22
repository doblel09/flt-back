using Flt.Application.Comun;
using Flt.Application.Salud;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

[ApiController]
[Route("v1/salud")]
public sealed class SaludController(ISaludService salud) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<SaludDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorDto>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var resultado = await salud.ObtenerAsync(cancellationToken);
        if (resultado.EsSaludable)
            return Ok(resultado.Salud);

        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            new ErrorDto(CodigosError.BaseDatosNoDisponible, "El servicio no está disponible por ahora. Intenta de nuevo en unos minutos."));
    }
}
