using Flt.Application.Emails;
using Flt.Domain;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Emails;

internal sealed class OutgoingEmailStore(FltDbContext db) : IOutgoingEmailStore
{
    public async Task AddAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
        => await db.OutgoingEmails.AddAsync(email, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTimeOffset now, int take, CancellationToken cancellationToken = default)
        => await db.OutgoingEmails.AsNoTracking()
            .Where(e => e.Status == EmailStatus.Pending && e.NextAttemptAt <= now)
            .OrderBy(e => e.NextAttemptAt)
            .Select(e => e.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<OutgoingEmail?> TryClaimAsync(Guid id, DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken = default)
    {
        // Un solo UPDATE condicionado: si dos vueltas compiten por el mismo correo, solo una lo reserva.
        var claimedUntil = now + lease;
        var rows = await db.OutgoingEmails
            .Where(e => e.Id == id && e.Status == EmailStatus.Pending && e.NextAttemptAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, claimedUntil), cancellationToken);
        if (rows == 0) return null;

        return await db.OutgoingEmails.AsTracking().SingleAsync(e => e.Id == id, cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => db.SaveChangesAsync(cancellationToken);

    public async Task<IReadOnlyList<OutgoingEmail>> ListByReferenceForUpdateAsync(EmailReferenceType referenceType, Guid referenceId, CancellationToken cancellationToken = default)
        => await db.OutgoingEmails.AsTracking()
            .Where(e => e.ReferenceType == referenceType && e.ReferenceId == referenceId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OutgoingEmail>> ListFailedAsync(int take, CancellationToken cancellationToken = default)
        => await db.OutgoingEmails.AsNoTracking()
            .Where(e => e.Status == EmailStatus.Failed)
            .OrderByDescending(e => e.LastAttemptAt)
            .ThenBy(e => e.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> CountSinceAsync(EmailTemplate template, Guid referenceId, DateTimeOffset since, CancellationToken cancellationToken = default)
        => db.OutgoingEmails.CountAsync(e => e.Template == template && e.ReferenceId == referenceId && e.CreatedAt > since, cancellationToken);
}
