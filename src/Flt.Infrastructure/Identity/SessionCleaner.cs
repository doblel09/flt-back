using Flt.Application.Auth;
using Flt.Application.Common;
using Flt.Domain;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Identity;

/// <summary>Borra las sesiones vencidas y las revocadas hace tiempo. Repetirlo es inofensivo.</summary>
public sealed class SessionCleaner(FltIdentityDbContext db, IClock clock, AuthOptions options)
{
    public Task<int> PurgeAsync(CancellationToken cancellationToken = default)
        => db.Sessions
            .Where(Session.PurgeablePredicate(clock.UtcNow, options.SessionCleanup.RevokedRetention))
            .ExecuteDeleteAsync(cancellationToken);
}
