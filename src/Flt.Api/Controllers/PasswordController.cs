using Flt.Api.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Flt.Application.Common;
using Flt.Application.Passwords;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Cambio de contraseña por un enlace de un solo uso (005). Público: quien lo usa no tiene sesión.</summary>
[ApiController]
[AllowAnonymous]
[Route("v1/auth/password")]
public sealed class PasswordController(IPasswordService passwords) : ControllerBase
{
    /// <summary>Responde igual exista o no la cuenta, para no revelar qué correos la tienen.</summary>
    [HttpPost("link")]
    [EnableRateLimiting(RateLimitPolicies.PasswordLink)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> RequestLink([FromBody] RequestPasswordLinkRequest? request, CancellationToken cancellationToken)
    {
        await passwords.RequestLinkAsync(request?.Email, cancellationToken);
        return Accepted();
    }

    [HttpPut]
    [EnableRateLimiting(RateLimitPolicies.AuthAttempts)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetPassword([FromBody] SetPasswordRequest? request, CancellationToken cancellationToken)
    {
        var result = await passwords.SetPasswordAsync(request ?? new SetPasswordRequest(null, null, null), cancellationToken);
        return result switch
        {
            PasswordResult.Ok => NoContent(),
            PasswordResult.InvalidLink => BadRequest(new ErrorDto(ErrorCodes.InvalidLink, "El enlace venció o ya se usó. Pide otro.")),
            PasswordResult.PasswordsDoNotMatch => BadRequest(new ErrorDto(ErrorCodes.PasswordsDoNotMatch, "Las dos contraseñas no coinciden.")),
            _ => BadRequest(new ErrorDto(ErrorCodes.WeakPassword,
                "La contraseña debe tener al menos 12 caracteres, con mayúscula, minúscula, número y símbolo.")),
        };
    }
}
