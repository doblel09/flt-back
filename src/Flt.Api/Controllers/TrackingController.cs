using Flt.Api.RateLimiting;
using Flt.Application.Orders;
using Flt.Domain.Files;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.Controllers;

/// <summary>El seguimiento de una orden con su enlace privado (SEG-01). Sin reglas: las aplica el servicio.</summary>
[ApiController]
public sealed class TrackingController(ITrackingService tracking, IPaymentProofService proofs) : ControllerBase
{
    [HttpGet("v1/tracking/{code}")]
    [AllowAnonymous]
    [ProducesResponseType<TrackingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(string code, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store"; // es privado: nada de cachés compartidas
        return Ok(await tracking.GetAsync(code, cancellationToken));
    }

    [HttpPost("v1/tracking/{code}/response")]
    [AllowAnonymous]
    [ProducesResponseType<TrackingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Respond(string code, ProposalResponseRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await tracking.RespondAsync(code, request, cancellationToken));
    }

    /// <summary>
    /// TIE-03 (026): el cliente sube el comprobante de su transferencia (imagen o PDF de hasta 10 MB, por su contenido) con el enlace de su orden.
    /// Un envío lleva un solo archivo; el servidor corta lo que pase de 12 MB sin leerlo completo. Sube uno nuevo mientras el anterior sigue por verificar o si lo rechazaron.
    /// </summary>
    [HttpPost("v1/tracking/{code}/proof")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Orders)]
    [RequestSizeLimit(FileRules.MaxRequestBytes)]
    [ProducesResponseType<TrackingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadProof(string code, IFormFile? file, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (file is null)
            throw new Flt.Application.Common.ApiException(System.Net.HttpStatusCode.BadRequest, Flt.Application.Common.ErrorCodes.NoFile, "Elige el comprobante para subir.");
        await using var stream = file.OpenReadStream();
        return Ok(await proofs.UploadAsync(code, stream, file.FileName, cancellationToken));
    }

    [HttpDelete("v1/tracking/{code}/appointment")]
    [AllowAnonymous]
    [ProducesResponseType<TrackingDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelAppointment(string code, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await tracking.CancelAppointmentAsync(code, cancellationToken));
    }
}
