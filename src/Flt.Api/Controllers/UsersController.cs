using System.Security.Claims;
using Flt.Application.Authorization;
using Flt.Application.Common;
using Flt.Application.Passwords;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Usuarios del panel, solo para el administrador (USR-03). Sin reglas: las aplica el servicio.</summary>
[ApiController]
[Route("v1/panel/users")]
[Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
public sealed class UsersController(IUserAdminService users) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<UserListItemDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
        => Ok(await users.ListAsync(CurrentUserId(), cancellationToken));

    [HttpPut("{id:guid}/status")]
    [ProducesResponseType<UserListItemDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] SetUserStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await users.SetStatusAsync(id, request.IsActive!.Value, CurrentUserId(), cancellationToken);
        return result.Status switch
        {
            UserAdminStatus.Ok => Ok(result.User),
            UserAdminStatus.AdministratorCannotBeDeactivated => Conflict(new ErrorDto(ErrorCodes.AdministratorCannotBeDeactivated,
                "El administrador no se puede desactivar.")),
            _ => NotFound(new ErrorDto(ErrorCodes.UserNotFound, "No se encontró ese usuario.")),
        };
    }

    private Guid CurrentUserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
