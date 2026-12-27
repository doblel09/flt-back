using System.Security.Claims;
using Flt.Application.Authorization;
using Flt.Application.Chatbot;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>La clave del chatbot (BOT-10), solo para el administrador. Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/panel/api-keys")]
[Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
public sealed class ApiKeysController(IApiKeyService keys) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ApiKeyDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) => Ok(await keys.ListAsync(cancellationToken));

    /// <summary>La única respuesta que lleva la clave completa.</summary>
    [HttpPost]
    [ProducesResponseType<ApiKeyCreatedDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        var created = await keys.CreateAsync(request, CurrentUserId(), cancellationToken);
        return Created($"v1/panel/api-keys/{created.Id}", created);
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken)
    {
        await keys.RevokeAsync(id, CurrentUserId(), cancellationToken);
        return NoContent();
    }

    private Guid CurrentUserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
