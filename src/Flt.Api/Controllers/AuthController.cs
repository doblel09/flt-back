using Flt.Api.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using Flt.Api.Auth;
using Flt.Application.Auth;
using Flt.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

/// <summary>Inicio de sesión en dos pasos. Sin reglas de negocio: solo traduce entre HTTP, cookies y el servicio.</summary>
[ApiController]
[Route("v1/auth")]
public sealed class AuthController(IAuthService auth, AuthCookies cookies, AuthOptions options, IClock clock) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous] // la sesión se prueba con la contraseña, el segundo paso o el refresh
    [EnableRateLimiting(RateLimitPolicies.AuthAttempts)]
    [ProducesResponseType<LoginResultDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await auth.LoginAsync(request, cancellationToken);
        if (!result.Succeeded) return Fail(result.Error!.Value);

        cookies.SetPending(Response, result.Value!.PendingToken, clock.UtcNow);
        return Ok(new LoginResultDto(result.Value.Step));
    }

    [HttpPost("second-step/enrollment")]
    [AllowAnonymous] // la sesión se prueba con la contraseña, el segundo paso o el refresh
    [ProducesResponseType<EnrollmentDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> BeginEnrollment(CancellationToken cancellationToken)
    {
        var result = await auth.BeginEnrollmentAsync(Request.Cookies[AuthCookies.Pending], cancellationToken);
        return result.Succeeded ? Ok(result.Value) : Fail(result.Error!.Value);
    }

    [HttpPost("second-step/enrollment/confirm")]
    [AllowAnonymous] // la sesión se prueba con la contraseña, el segundo paso o el refresh
    [EnableRateLimiting(RateLimitPolicies.AuthAttempts)]
    [ProducesResponseType<SessionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmEnrollment([FromBody] SecondStepRequest request, CancellationToken cancellationToken)
        => OpenSession(await auth.ConfirmEnrollmentAsync(Request.Cookies[AuthCookies.Pending], request, cancellationToken));

    [HttpPost("second-step")]
    [AllowAnonymous] // la sesión se prueba con la contraseña, el segundo paso o el refresh
    [EnableRateLimiting(RateLimitPolicies.AuthAttempts)]
    [ProducesResponseType<SessionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifySecondStep([FromBody] SecondStepRequest request, CancellationToken cancellationToken)
        => OpenSession(await auth.VerifySecondStepAsync(Request.Cookies[AuthCookies.Pending], request, cancellationToken));

    [HttpPost("refresh")]
    [AllowAnonymous] // la sesión se prueba con la contraseña, el segundo paso o el refresh
    [ProducesResponseType<SessionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        var result = await auth.RefreshAsync(Request.Cookies[AuthCookies.Refresh], cancellationToken);
        if (!result.Succeeded)
        {
            cookies.ClearSession(Response); // el navegador deja de mandar cookies que ya no sirven
            return Fail(result.Error!.Value);
        }
        return OpenSession(result);
    }

    [HttpGet("session")]
    [Authorize]
    [ProducesResponseType<SessionDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSession(CancellationToken cancellationToken)
    {
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(long.Parse(User.FindFirstValue("exp")!));
        var result = await auth.GetSessionAsync(CurrentUserId(), expiresAt, cancellationToken);
        return result.Succeeded ? Ok(result.Value) : Fail(result.Error!.Value);
    }

    [HttpDelete("session")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await auth.LogoutAsync(Guid.Parse(User.FindFirstValue(Infrastructure.Auth.TokenService.SessionIdClaim)!), cancellationToken);
        cookies.ClearAll(Response);
        return NoContent();
    }

    private Guid CurrentUserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private IActionResult OpenSession(AuthResult<SessionTokens> result)
    {
        if (!result.Succeeded) return Fail(result.Error!.Value);

        // Los tokens solo viajan en cookies; el cuerpo trae al usuario y cuándo vence el acceso.
        cookies.SetSession(Response, result.Value!, clock.UtcNow);
        return Ok(result.Value!.Session);
    }

    private ObjectResult Fail(AuthError error) => StatusCode(error switch
    {
        AuthError.LockedOut => StatusCodes.Status423Locked,
        AuthError.SecondStepAlreadyActive => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status401Unauthorized,
    }, error.ToDto(options));
}
