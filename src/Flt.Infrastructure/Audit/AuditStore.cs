using Flt.Application.Audit;
using Flt.Domain;
using Flt.Infrastructure.Persistence;

namespace Flt.Infrastructure.Audit;

/// <summary>Agrega la línea al contexto: se guarda junto con el cambio, en la misma transacción.</summary>
public sealed class AuditStore(FltDbContext db) : IAuditStore
{
    public void Add(AuditEntry entry) => db.AuditEntries.Add(entry);
}
