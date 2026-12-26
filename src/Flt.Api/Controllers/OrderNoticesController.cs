using Flt.Application.Authorization;
using Flt.Application.Notices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>AVI-08: el administrador ve si el aviso de una orden del chatbot se envió, está pendiente o falló. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/panel/orders/{id:guid}/notice")]
[Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
public sealed class OrderNoticesController(IOrderNoticeService notices) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<OrderNoticeDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) => Ok(await notices.GetStatusAsync(id, cancellationToken));
}
