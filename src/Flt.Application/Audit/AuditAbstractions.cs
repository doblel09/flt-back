namespace Flt.Application.Audit;

/// <summary>Quién hace la petición. Null cuando no hay sesión (por ejemplo, un proceso en segundo plano).</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
}

public interface IAuditStore
{
    void Add(Domain.AuditEntry entry);
}

/// <summary>
/// El historial de cambios (SEG-03). <c>Record</c> solo agrega la línea al contexto: se guarda junto con el cambio
/// cuando el servicio guarda el suyo, así no puede quedar uno sin el otro.
/// </summary>
public interface IAuditService
{
    void Record(string entityType, string entityId, string action, string? oldValue, string? newValue);
}
