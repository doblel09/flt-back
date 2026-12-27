using Flt.Application.Agenda;
using Flt.Application.Files;
using Flt.Domain.Files;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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

    public async Task<IExclusiveScope> BeginChatbotUploadAsync(Guid apiKeyId, string conversationId, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (db.Database.IsNpgsql())
        {
            // Un candado por clave y conversación hasta el final de la transacción: el tope de fotos sin reclamar se cuenta de una en una.
            var key = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"flt.bot-photos|{apiKeyId}/{conversationId}")), 0);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
        }

        return new Scope(transaction);
    }

    public Task<int> CountUnclaimedChatbotPhotosAsync(Guid apiKeyId, string conversationId, DateTime createdAfterUtc, CancellationToken cancellationToken)
        => db.Files.CountAsync(f => f.UploadedByApiKeyId == apiKeyId && f.UploadConversationId == conversationId && f.OwnerId == null && f.CreatedAtUtc > createdAfterUtc, cancellationToken);

    public Task<int> CountUnclaimedVisitorPhotosAsync(string visitor, DateTime createdAfterUtc, CancellationToken cancellationToken)
        => db.Files.CountAsync(f => f.UploadedByVisitor == visitor && f.OwnerId == null && f.CreatedAtUtc > createdAfterUtc, cancellationToken);

    private sealed class Scope(IDbContextTransaction transaction) : IExclusiveScope
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
