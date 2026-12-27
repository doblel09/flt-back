using Flt.Application.Chatbot;
using Flt.Application.Settings;
using Flt.Domain.Chatbot;
using Flt.Infrastructure.Persistence;
using Flt.Application.Agenda;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flt.Infrastructure.Chatbot;

public sealed class ApiKeyStore(FltDbContext db) : IApiKeyStore
{
    public async Task<IReadOnlyList<ApiKey>> ListAsync(CancellationToken cancellationToken)
        => (await db.ApiKeys.AsNoTracking().ToListAsync(cancellationToken))
            .OrderByDescending(k => k.IsActive).ThenByDescending(k => k.CreatedAtUtc).ToList();

    public Task<int> CountActiveAsync(CancellationToken cancellationToken) => db.ApiKeys.CountAsync(k => k.IsActive, cancellationToken);

    public Task<ApiKey?> FindAsync(Guid id, CancellationToken cancellationToken) => db.ApiKeys.FirstOrDefaultAsync(k => k.Id == id, cancellationToken);

    public Task<ApiKey?> FindByHashAsync(string hash, CancellationToken cancellationToken) => db.ApiKeys.FirstOrDefaultAsync(k => k.KeyHash == hash, cancellationToken);

    public async Task<IExclusiveScope> BeginExclusiveAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({0x464C5441L})", cancellationToken);

        return new Scope(transaction);
    }

    private sealed class Scope(IDbContextTransaction transaction) : IExclusiveScope
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }

    public void Add(ApiKey key) => db.ApiKeys.Add(key);

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" }
                                          || e.InnerException?.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new DuplicateRecordException(e);
        }
    }
}
