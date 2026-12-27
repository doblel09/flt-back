using Flt.Application.Authorization;
using Flt.Application.Catalog;
using Flt.Application.Orders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>
/// Los comprobantes de transferencia en el panel (TIE-03, 026). Entra quien tenga alguna área; el servicio revisa el área del tipo de la orden
/// (la tienda es del vendedor; reparaciones y equipos, del técnico; el administrador, todo). Sin reglas aquí.
/// </summary>
[ApiController]
[Route("v1/panel/payment-proofs")]
[Authorize(Policy = AuthorizationPolicies.CanAccessPanel)]
public sealed class PaymentProofsController(IPaymentProofService proofs, IAuthorizationService authorization) : ControllerBase
{
    private async Task<ProductAccess> AccessAsync() => new(
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessIntercom)).Succeeded,
        (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessElectronics)).Succeeded);

    /// <summary>Aprueba o rechaza (con motivo) un comprobante por verificar. Devuelve el detalle de la orden.</summary>
    [HttpPost("{id:guid}/verify")]
    [ProducesResponseType<OrderDetailDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Verify(Guid id, VerifyProofRequest request, CancellationToken cancellationToken)
        => Ok(await proofs.VerifyAsync(id, request, await AccessAsync(), cancellationToken));

    /// <summary>La URL temporal del archivo del comprobante. No se guarda en ninguna caché.</summary>
    [HttpGet("{id:guid}/file")]
    [ProducesResponseType<ProofFileDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> File(Guid id, CancellationToken cancellationToken)
    {
        var url = await proofs.GetFileAsync(id, await AccessAsync(), cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return Ok(url);
    }
}
