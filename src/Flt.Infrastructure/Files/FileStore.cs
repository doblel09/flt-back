using Flt.Application.Files;
using Flt.Domain.Files;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Files;

public sealed class FileStore(FltDbContext db) : IFileStore
{
    public void Add(StoredFile file) => db.Files.Add(file);

    public Task<StoredFile?> FindAsync(Guid id, CancellationToken cancellationToken) => db.Files.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);

    public async Task<IReadOnlyList<StoredFile>> ListOrphansAsync(DateTime createdBeforeUtc, CancellationToken cancellationToken)
        => await db.Files.Where(f => f.OwnerId == null && f.CreatedAtUtc <= createdBeforeUtc).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StoredFile>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        => await db.Files.Where(f => ids.Contains(f.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StoredFile>> ListByOwnerAsync(string ownerKind, Guid ownerId, CancellationToken cancellationToken)
        => await db.Files.Where(f => f.OwnerKind == ownerKind && f.OwnerId == ownerId).OrderBy(f => f.CreatedAtUtc).ToListAsync(cancellationToken);

    public void Remove(StoredFile file) => db.Files.Remove(file);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
