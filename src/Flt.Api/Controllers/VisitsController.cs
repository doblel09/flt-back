using Flt.Application.Visits;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>El cobro de la visita (TAR-03, TAR-04, REP-03). Público; sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/visits")]
[AllowAnonymous]
public sealed class VisitsController(IVisitQuoteService quotes) : ControllerBase
{
    [HttpPost("quote")]
    // Sin política propia: cuenta el límite general de quien no tiene sesión (Public). Orders (5 por hora) no sirve:
    // quien arrastra el mapa pide un cobro en cada parada.
    [ProducesResponseType<VisitQuoteDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Quote([FromBody] QuoteVisitRequest request, CancellationToken cancellationToken)
        => Ok(await quotes.QuoteAsync(request, cancellationToken));
}
