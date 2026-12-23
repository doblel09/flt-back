using Flt.Application.Auth;
using Flt.Application.Common;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// Una consulta por petición: la sesión no está revocada ni vencida, el usuario sigue activo y su rol es el
/// mismo que trae el token. Por eso desactivar a alguien o cambiarle el rol surte efecto al instante.
/// </summary>
public sealed class SessionValidator(FltIdentityDbContext db, IClock clock) : ISessionValidator
{
    public async Task<bool> IsValidAsync(Guid sessionId, Guid userId, string role, CancellationToken cancellationToken)
    {
        var row = await db.Sessions.AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .Join(db.Users, s => s.UserId, u => u.Id, (s, u) => new { Session = s, User = u })
            .Select(x => new { x.Session.RevokedAt, x.Session.RefreshExpiresAt, x.User.IsActive, x.User.Role })
            .SingleOrDefaultAsync(cancellationToken);

        return row is { IsActive: true, RevokedAt: null }
               && clock.UtcNow < row.RefreshExpiresAt
               && row.Role.ToString() == role;
    }
}
