using Flt.Application.Common;
using Flt.Application.Passwords;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Identity;

public sealed class UserDirectory(FltIdentityDbContext db, IClock clock) : IUserDirectory
{
    public async Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken cancellationToken)
        => (await db.Users.AsNoTracking().ToListAsync(cancellationToken)).Select(ToDirectoryUser).ToList();

    public async Task<DirectoryUser?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        return user is null ? null : ToDirectoryUser(user);
    }

    public async Task<DirectoryUser?> SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken)
    {
        var changed = await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, isActive), cancellationToken);
        if (changed == 0) return null;

        // Además de que la sesión se revisa en cada petición, se cierran: al activarlo de nuevo no reviven.
        if (!isActive) await UserSessions.RevokeAllAsync(db, userId, clock.UtcNow, cancellationToken);
        return await FindAsync(userId, cancellationToken);
    }

    private static DirectoryUser ToDirectoryUser(User user) => new(user.Id, user.Name, user.Email ?? "", user.Role, user.IsActive);
}
