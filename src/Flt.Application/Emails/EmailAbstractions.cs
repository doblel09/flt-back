using Flt.Domain;

namespace Flt.Application.Emails;

/// <summary>Un correo ya generado: asunto, HTML, versión de solo texto (COR-03) y, si el modelo lo trae, un adjunto.</summary>
public sealed record RenderedEmail(string Subject, string Html, string Text, EmailAttachment? Attachment = null);

/// <summary>Un archivo adjunto (la factura en PDF, FAC-09).</summary>
public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>Plantilla y modelo a HTML y texto.</summary>
public interface IEmailRenderer
{
    Task<RenderedEmail> RenderAsync(IEmailModel model, CancellationToken cancellationToken = default);
}

/// <summary>Entrega el correo al proveedor. Si no puede, lanza <see cref="EmailDeliveryException"/>.</summary>
public interface IEmailSender
{
    Task SendAsync(string recipient, RenderedEmail email, CancellationToken cancellationToken = default);
}

public sealed class EmailDeliveryException(EmailFailureReason reason, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public EmailFailureReason Reason { get; } = reason;
}

/// <summary>
/// Arma el modelo de una plantilla al momento de enviar, a partir del registro al que apunta el correo.
/// Así el enlace de «crear contraseña» se genera al enviar y nunca se guarda. Los reales llegan con el 005.
/// </summary>
public interface IEmailModelProvider
{
    EmailTemplate Template { get; }

    Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default);
}

public interface IEmailQueue
{
    Task<Guid> EnqueueAsync(EmailTemplate template, string recipient, EmailReferenceType referenceType, Guid referenceId,
        CancellationToken cancellationToken = default);
}

public interface IOutgoingEmailStore
{
    Task AddAsync(OutgoingEmail email, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTimeOffset now, int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reserva el correo de forma atómica (corre su próximo intento hasta <c>now + lease</c>) y lo devuelve.
    /// Null si otra vuelta lo reservó antes o ya no está pendiente.
    /// </summary>
    Task<OutgoingEmail?> TryClaimAsync(Guid id, DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Los correos ligados a un registro, con seguimiento de cambios; se guardan con el siguiente guardado del contexto.</summary>
    Task<IReadOnlyList<OutgoingEmail>> ListByReferenceForUpdateAsync(EmailReferenceType referenceType, Guid referenceId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OutgoingEmail>> ListFailedAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>Cuántos correos de esa plantilla se pusieron en cola para ese registro desde <paramref name="since"/>.</summary>
    Task<int> CountSinceAsync(EmailTemplate template, Guid referenceId, DateTimeOffset since, CancellationToken cancellationToken = default);
}

/// <summary>Al modelo le falta algún dato obligatorio: el correo no se genera (COR-01).</summary>
public sealed class InvalidEmailModelException(IReadOnlyList<string> missingFields)
    : Exception($"Al correo le faltan datos obligatorios: {string.Join(", ", missingFields)}.")
{
    public IReadOnlyList<string> MissingFields { get; } = missingFields;
}
