namespace Flt.Domain;

/// <summary>Una línea del historial (SEG-03): quién cambió qué y cuándo. Solo se agrega: nunca se modifica ni se borra.</summary>
public sealed class AuditEntry
{
    public const int MaxValueLength = 2000;

    // Para EF Core.
    private AuditEntry() { }

    public Guid Id { get; private set; }
    public string EntityType { get; private set; } = "";
    public string EntityId { get; private set; } = "";
    public string Action { get; private set; } = "";
    public string? OldValue { get; private set; }
    public string? NewValue { get; private set; }

    /// <summary>Quién lo hizo. Null si lo hizo el sistema (un proceso, sin sesión).</summary>
    public Guid? UserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static AuditEntry Record(string entityType, string entityId, string action, string? oldValue, string? newValue, Guid? userId, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(entityType)) throw new ArgumentException("Falta la entidad.", nameof(entityType));
        if (string.IsNullOrWhiteSpace(entityId)) throw new ArgumentException("Falta el identificador.", nameof(entityId));
        if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Falta la acción.", nameof(action));
        if (oldValue?.Length > MaxValueLength) throw new ArgumentException("El valor anterior es demasiado largo.", nameof(oldValue));
        if (newValue?.Length > MaxValueLength) throw new ArgumentException("El valor nuevo es demasiado largo.", nameof(newValue));

        return new AuditEntry
        {
            Id = Guid.NewGuid(),
            EntityType = entityType.Trim(),
            EntityId = entityId.Trim(),
            Action = action.Trim(),
            OldValue = oldValue,
            NewValue = newValue,
            UserId = userId,
            CreatedAt = now,
        };
    }
}
