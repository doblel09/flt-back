using System.Collections.Concurrent;
using Flt.Application.Agenda;
using Flt.Application.Drafts;
using Flt.Application.Settings;
using Flt.Domain.Drafts;
using Flt.Domain.Orders;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Flt.Infrastructure.Drafts;

public sealed class OrderDraftStore(FltDbContext db) : IOrderDraftStore
{
    // Sin PostgreSQL (las pruebas con SQLite), el turno por borrador es un semáforo del proceso.
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> LocalGates = new();

    public async Task<IExclusiveScope> BeginExclusiveAsync(Guid apiKeyId, string conversationId, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (db.Database.IsNpgsql())
        {
            // Un candado por clave y conversación hasta el final de la transacción: el máximo de abiertos se cuenta de uno en uno.
            var key = LockKey($"{apiKeyId}/{conversationId}");
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
        }

        return new Scope(transaction);
    }

    public async Task<IAsyncDisposable> LockCompletionAsync(Guid draftId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsNpgsql())
        {
            var gate = LocalGates.GetOrAdd(draftId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken);
            return new LocalGate(gate);
        }

        // Otra conexión: el candado de sesión no depende de las transacciones de la hora y la existencia que van por dentro.
        var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT pg_advisory_lock(@key)", connection);
            command.Parameters.AddWithValue("key", LockKey("draft-completion/" + draftId));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        return new SessionLock(connection, LockKey("draft-completion/" + draftId));
    }

    /// <summary>Un número estable para el candado: los primeros 8 bytes de la huella del texto.</summary>
    private static long LockKey(string text) => BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("flt.drafts|" + text)), 0);

    public void Add(OrderDraft draft) => db.OrderDrafts.Add(draft);

    public void Remove(OrderDraft draft) => db.OrderDrafts.Remove(draft);

    public void AddNotice(Flt.Domain.Notices.OrderNotice notice) => db.OrderNotices.Add(notice);

    public Task<bool> HasNoticeAsync(Guid orderId, CancellationToken cancellationToken) => db.OrderNotices.AnyAsync(n => n.OrderId == orderId, cancellationToken);

    public Task<OrderDraft?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken)
        => db.OrderDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.TokenHash == tokenHash, cancellationToken);

    public Task<OrderDraft?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken)
        => db.OrderDrafts.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<OrderDraft?> FindByIdempotencyAsync(Guid apiKeyId, string idempotencyKey, CancellationToken cancellationToken)
        => db.OrderDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.ApiKeyId == apiKeyId && d.IdempotencyKey == idempotencyKey, cancellationToken);

    public Task<int> CountOpenAsync(Guid apiKeyId, string conversationId, DateTime nowUtc, CancellationToken cancellationToken)
        => db.OrderDrafts.CountAsync(d => d.ApiKeyId == apiKeyId && d.ConversationId == conversationId && d.Status == DraftStatus.Open && d.ExpiresAtUtc > nowUtc, cancellationToken);

    public async Task<IReadOnlyList<OrderDraft>> ListForPanelAsync(CancellationToken cancellationToken)
        => await db.OrderDrafts.AsNoTracking().Where(d => d.Status != DraftStatus.Completed).OrderByDescending(d => d.CreatedAtUtc).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OrderDraft>> ListOpenForUpdateAsync(DateTime nowUtc, CancellationToken cancellationToken)
        => await db.OrderDrafts.Where(d => d.Status == DraftStatus.Open && d.ExpiresAtUtc > nowUtc).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OrderDraft>> ListExpiredOpenForUpdateAsync(DateTime nowUtc, CancellationToken cancellationToken)
        => await db.OrderDrafts.Where(d => d.Status == DraftStatus.Open && d.ExpiresAtUtc <= nowUtc).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OrderDraft>> ListExpiredBeforeForUpdateAsync(DateTime expiredAtOrBeforeUtc, CancellationToken cancellationToken)
        => await db.OrderDrafts.Where(d => d.ExpiresAtUtc <= expiredAtOrBeforeUtc).ToListAsync(cancellationToken);

    public Task<Order?> FindOrderByDraftAsync(Guid draftId, CancellationToken cancellationToken)
        => db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.DraftId == draftId, cancellationToken);

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" }
                                          || e.InnerException?.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new DuplicateRecordException(e);
        }
    }

    private sealed class Scope(IDbContextTransaction transaction) : IExclusiveScope
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }

    private sealed class LocalGate(SemaphoreSlim gate) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            gate.Release();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SessionLock(NpgsqlConnection connection, long key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
                command.Parameters.AddWithValue("key", key);
                await command.ExecuteNonQueryAsync();
            }
            catch
            {
                // Si la conexión ya se perdió, PostgreSQL suelta el candado de esa sesión por su cuenta.
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }
}
