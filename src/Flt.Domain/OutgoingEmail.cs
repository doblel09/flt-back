namespace Flt.Domain;

/// <summary>
/// Un correo por enviar. Guarda quién lo recibe, qué plantilla usa y a qué registro corresponde, nunca su contenido:
/// el modelo (con el enlace, por ejemplo) se arma al enviar y no se guarda.
/// </summary>
public sealed class OutgoingEmail
{
    // Para EF Core.
    private OutgoingEmail() { }

    public Guid Id { get; private set; }
    public EmailTemplate Template { get; private set; }
    public string Recipient { get; private set; } = "";
    public EmailReferenceType ReferenceType { get; private set; }
    public Guid ReferenceId { get; private set; }
    public EmailStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset? LastAttemptAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public EmailFailureReason? FailureReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }

    public static OutgoingEmail Queue(EmailTemplate template, string recipient, EmailReferenceType referenceType, Guid referenceId, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(recipient) || !recipient.Contains('@'))
            throw new ArgumentException("El destinatario no es una dirección de correo.", nameof(recipient));

        return new OutgoingEmail
        {
            Id = Guid.NewGuid(),
            Template = template,
            Recipient = recipient.Trim(),
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            Status = EmailStatus.Pending,
            NextAttemptAt = now,
            CreatedAt = now,
        };
    }

    public bool IsDueAt(DateTimeOffset now) => Status == EmailStatus.Pending && NextAttemptAt <= now;

    public void MarkSent(DateTimeOffset now)
    {
        EnsurePending();
        Attempts++;
        LastAttemptAt = now;
        SentAt = now;
        FailureReason = null;
        Status = EmailStatus.Sent;
    }

    /// <summary>Falló este intento: programa el siguiente o, si ya no quedan, pasa a Failed.</summary>
    public void RegisterFailure(EmailFailureReason reason, DateTimeOffset now, EmailRetryPolicy policy)
    {
        EnsurePending();
        Attempts++;
        LastAttemptAt = now;
        FailureReason = reason;

        var delay = policy.DelayAfter(Attempts);
        if (delay is null) Status = EmailStatus.Failed;
        else NextAttemptAt = now + delay.Value;
    }

    /// <summary>Falló de una forma que no mejora al reintentar (por ejemplo, un dato faltante): pasa a Failed ya.</summary>
    public void FailPermanently(EmailFailureReason reason, DateTimeOffset now)
    {
        EnsurePending();
        Attempts++;
        LastAttemptAt = now;
        FailureReason = reason;
        Status = EmailStatus.Failed;
    }

    /// <summary>Borrado de datos (SEG-07/08): quita la dirección y, si seguía pendiente, lo cancela sin más intentos (Failed por dato faltante).</summary>
    public void Erase()
    {
        Recipient = $"borrado-{Id:N}@datos-borrados.invalid";
        if (Status != EmailStatus.Pending) return;
        FailureReason = EmailFailureReason.MissingData;
        Status = EmailStatus.Failed;
    }

    private void EnsurePending()
    {
        if (Status != EmailStatus.Pending)
            throw new InvalidOperationException($"El correo ya terminó ({Status}) y no se puede cambiar.");
    }
}
