using Flt.Application.Auth;
using Flt.Domain;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Identity;

public sealed class SessionStore(FltIdentityDbContext db) : ISessionStore
{
    public async Task AddAsync(Session session, CancellationToken cancellationToken)
        => await db.Sessions.AddAsync(session, cancellationToken);

    public Task<Session?> FindByRefreshHashAsync(string refreshTokenHash, CancellationToken cancellationToken)
        => db.Sessions.FirstOrDefaultAsync(
            s => s.RefreshTokenHash == refreshTokenHash || s.PreviousRefreshTokenHash == refreshTokenHash, cancellationToken);

    public Task<Session?> FindAsync(Guid sessionId, CancellationToken cancellationToken)
        => db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);

    public async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}
