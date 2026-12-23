using Flt.Application.Authorization;
using Flt.Application.Emails;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Flt.Api.Controllers;

[ApiController]
[Route("v1/panel/emails")]
[Authorize(Policy = AuthorizationPolicies.RequireAdministrator)]
public sealed class EmailsController(IFailedEmailsService failedEmails) : ControllerBase
{
    /// <summary>Correos que ya no se volverán a intentar, los más recientes primero (COR-04).</summary>
    [HttpGet("failed")]
    [ProducesResponseType<IReadOnlyList<FailedEmailDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetFailed(CancellationToken cancellationToken)
        => Ok(await failedEmails.GetAsync(cancellationToken));
}
