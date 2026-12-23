using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Identity;

internal static class UserSessions
{
    /// <summary>Cierra todas las sesiones abiertas del usuario: ni el acceso ni el refresh vuelven a servir.</summary>
    public static async Task RevokeAllAsync(FltIdentityDbContext db, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var open = await db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null).ToListAsync(cancellationToken);
        foreach (var session in open) session.Revoke(now);
        if (open.Count > 0) await db.SaveChangesAsync(cancellationToken);
    }
}
