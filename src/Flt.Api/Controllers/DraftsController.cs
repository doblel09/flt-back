using Flt.Api.RateLimiting;
using Flt.Application.Authorization;
using Flt.Application.Drafts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.Controllers;

/// <summary>
/// 028.5: el enlace privado de un borrador (BOR-04 a BOR-06), sin cuenta. El código va en la ruta; las respuestas llevan
/// <c>Cache-Control: no-store</c>, <c>Referrer-Policy: no-referrer</c> y <c>X-Robots-Tag: noindex</c> (las pone <c>DraftLinkHeadersMiddleware</c>). Sin reglas: las aplica el servicio.
/// </summary>
[ApiController]
public sealed class DraftsController(IOrderDraftService drafts) : ControllerBase
{
    [HttpGet("v1/drafts/{code}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.DraftLinks)]
    [ProducesResponseType<PublicDraftDto>(StatusCodes.Status200OK)]
    // El código es nullable a propósito: un código en blanco no debe dar un 400 distinto del aviso único (BOR-06).
    public async Task<IActionResult> Get(string? code, CancellationToken cancellationToken) => Ok(await drafts.GetPublicAsync(code ?? "", cancellationToken));

    [HttpPost("v1/drafts/{code}/complete")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Orders)]
    [ProducesResponseType<DraftCompletedDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Complete(string? code, [FromBody] CompleteDraftRequest request, CancellationToken cancellationToken)
        => Ok(await drafts.CompleteAsync(code ?? "", request, cancellationToken));
}

/// <summary>BOR-12, BOR-06: el administrador ve y anula los borradores del chatbot. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/panel/drafts")]
[Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
public sealed class PanelDraftsController(IOrderDraftService drafts) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AdminDraftDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await drafts.ListAsync(cancellationToken));

    /// <summary>Anular es idempotente: repetirlo da 204.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken)
    {
        await drafts.RevokeAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("revoke-open")]
    [ProducesResponseType<RevokeOpenDraftsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RevokeOpen(CancellationToken cancellationToken) => Ok(await drafts.RevokeOpenAsync(cancellationToken));
}
