using Flt.Application.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.IntegrationTests.Support;

/// <summary>
/// Rutas de ejemplo, solo del proyecto de pruebas, protegidas por las mismas políticas que usarán las reales
/// (reparaciones en el 012, facturas en el 015, tienda en el 025).
/// </summary>
[ApiController]
[Route("test")]
public sealed class ProbeController : ControllerBase
{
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
