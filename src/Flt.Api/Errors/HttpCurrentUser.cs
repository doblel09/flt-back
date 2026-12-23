using System.Security.Claims;
using Flt.Application.Audit;

namespace Flt.Api.Errors;

/// <summary>La persona de la sesión de esta petición. Sin petición o sin sesión, nadie.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId
        => Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
