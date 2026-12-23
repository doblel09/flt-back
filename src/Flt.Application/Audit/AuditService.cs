using Flt.Application.Common;
using Flt.Domain;

namespace Flt.Application.Audit;

public sealed class AuditService(IAuditStore store, ICurrentUser currentUser, IClock clock) : IAuditService
{
    public void Record(string entityType, string entityId, string action, string? oldValue, string? newValue)
        => store.Add(AuditEntry.Record(entityType, entityId, action, oldValue, newValue, currentUser.UserId, clock.UtcNow));
}
