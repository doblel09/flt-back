using System.Security.Claims;
using Flt.Api.RateLimiting;
using Flt.Application.Common;
using Flt.Application.Drafts;
using Flt.Application.Files;
using Flt.Domain.Files;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Flt.Api.Bot;

/// <summary>
/// 028.5: lo único que escribe el chatbot. Prepara borradores de orden (sin datos personales) y sube las fotos de un borrador de reparación.
/// El chatbot nunca crea una orden: el cliente la crea al completar el borrador en su enlace. Sin reglas: las aplican los servicios.
/// </summary>
public sealed class BotDraftsController(IOrderDraftService drafts, IFileService files) : BotControllerBase
{
    [HttpPost("drafts/repair")]
    [RequireConversation]
    [EnableRateLimiting(RateLimitPolicies.ChatbotDrafts)]
    [ProducesResponseType<DraftCreatedDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateRepair([FromBody] CreateRepairDraftRequest request, CancellationToken cancellationToken)
        => Created(await drafts.CreateRepairAsync(Caller(), request, cancellationToken));

    [HttpPost("drafts/installation")]
    [RequireConversation]
    [EnableRateLimiting(RateLimitPolicies.ChatbotDrafts)]
    [ProducesResponseType<DraftCreatedDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateInstallation([FromBody] CreateInstallationDraftRequest request, CancellationToken cancellationToken)
        => Created(await drafts.CreateInstallationAsync(Caller(), request, cancellationToken));

    [HttpPost("drafts/electronics")]
    [RequireConversation]
    [EnableRateLimiting(RateLimitPolicies.ChatbotDrafts)]
    [ProducesResponseType<DraftCreatedDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateElectronics([FromBody] CreateElectronicsDraftRequest request, CancellationToken cancellationToken)
        => Created(await drafts.CreateElectronicsAsync(Caller(), request, cancellationToken));

    /// <summary>
    /// Una foto para un borrador de reparación, con la misma revisión de contenido que la web (JPG, PNG o WebP reales, hasta 10 MB; hasta 3 por borrador).
    /// Queda sin dueño hasta que un borrador de esta conversación la reclama con <c>fileIds</c>; si nadie la reclama, se borra a las 24 horas.
    /// </summary>
    [HttpPost("files")]
    [RequireConversation]
    [RequestSizeLimit(FileRules.MaxRequestBytes)]
    [ProducesResponseType<UploadedFileDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> UploadPhoto(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null) throw new ApiException(System.Net.HttpStatusCode.BadRequest, ErrorCodes.NoFile, "Elige una foto para subir.");
        var caller = Caller();
        await using var stream = file.OpenReadStream();
        var uploaded = await files.UploadAsync(FilePurpose.CustomerPhoto, stream, file.FileName, cancellationToken, new ChatbotUploadOrigin(caller.ApiKeyId, caller.ConversationId));
        return StatusCode(StatusCodes.Status201Created, uploaded);
    }

    private IActionResult Created(DraftCreatedDto created) => StatusCode(StatusCodes.Status201Created, created);

    /// <summary>La clave y la conversación salen de la identidad que validó el esquema <c>ChatbotKey</c>, nunca del cuerpo.</summary>
    private DraftCaller Caller()
    {
        ChatbotKeyDefaults.TryGetApiKeyId(User, out var apiKeyId);
        return new DraftCaller(apiKeyId, drafts.ConversationRef(User.FindFirstValue(ChatbotKeyDefaults.ConversationClaim)!)); // solo la referencia: el identificador puede ser un teléfono
    }
}
