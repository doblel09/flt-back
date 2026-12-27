using Flt.Application.Authorization;
using Flt.Application.Files;
using Flt.Application.Visits;
using Flt.Domain.Files;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.Controllers;

/// <summary>Subir y abrir archivos (ARC-01 a ARC-05, IMG-01 a IMG-05). Sin reglas: las aplica el servicio.</summary>
[ApiController]
public sealed class FilesController(IFileService files, IAuthorizationService authorization, IVisitorContext visitor, IVisitorAddressHasher addressHasher) : ControllerBase
{
    /// <summary>Una foto del cliente. Un envío lleva un solo archivo; el servidor corta todo lo que pase de 12 MB sin leerlo completo (IMG-03).</summary>
    [HttpPost("v1/files")]
    [AllowAnonymous]
    [EnableRateLimiting(Flt.Api.RateLimiting.RateLimitPolicies.Uploads)] // 028.9: 10 por hora por visitante
    [RequestSizeLimit(FileRules.MaxRequestBytes)]
    [ProducesResponseType<UploadedFileDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> UploadCustomerPhoto(IFormFile? file, CancellationToken cancellationToken)
        => await Upload(FilePurpose.CustomerPhoto, file, cancellationToken, addressHasher.Hash(visitor.Ip));

    /// <summary>Una foto de producto: solo quien tiene sesión en el panel.</summary>
    [HttpPost("v1/panel/files/product-photos")]
    [Authorize(Policy = AuthorizationPolicies.CanAccessPanel)]
    [RequestSizeLimit(FileRules.MaxRequestBytes)]
    [ProducesResponseType<UploadedFileDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> UploadProductPhoto(IFormFile? file, CancellationToken cancellationToken)
        => await Upload(FilePurpose.ProductPhoto, file, cancellationToken);

    /// <summary>Responde 302 a una URL temporal de solo lectura (ARC-02), si quien pide puede verlo (ARC-03).</summary>
    [HttpGet("v1/files/{id:guid}")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> Open(Guid id, CancellationToken cancellationToken)
    {
        var isPanelUser = (await authorization.AuthorizeAsync(User, AuthorizationPolicies.CanAccessPanel)).Succeeded;
        var url = await files.GetReadUrlAsync(id, new FileViewer(isPanelUser), cancellationToken);
        Response.Headers.CacheControl = "no-store"; // la URL vence: no se debe guardar la redirección
        return Redirect(url);
    }

    private async Task<IActionResult> Upload(FilePurpose purpose, IFormFile? file, CancellationToken cancellationToken, string? visitorAddress = null)
    {
        if (file is null) return await Reject();
        await using var stream = file.OpenReadStream();
        var uploaded = await files.UploadAsync(purpose, stream, file.FileName, cancellationToken, visitor: visitorAddress);
        return Created($"/v1/files/{uploaded.Id}", uploaded);
    }

    private Task<IActionResult> Reject() => throw new Flt.Application.Common.ApiException(
        System.Net.HttpStatusCode.BadRequest, Flt.Application.Common.ErrorCodes.NoFile, "Elige una foto para subir.");
}
