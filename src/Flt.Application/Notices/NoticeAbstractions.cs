using Flt.Domain.Notices;

namespace Flt.Application.Notices;

/// <summary>
/// Opciones del aviso de orden completada (<c>Notices</c> en la configuración, 028.6). La dirección y el secreto salen solo del entorno
/// (<c>Notices__WebhookUrl</c> y <c>Notices__SigningSecret</c>) y nunca se muestran ni se registran. Sin dirección no se envía nada (AVI-07).
/// </summary>
public sealed class NoticeOptions
{
    public const string SectionName = "Notices";

    /// <summary>La única dirección a la que se llama (el webhook de n8n). Vacía: no se envía.</summary>
    public string? WebhookUrl { get; set; }

    /// <summary>El secreto compartido con n8n para firmar. Obligatorio si hay dirección.</summary>
    public string? SigningSecret { get; set; }

    /// <summary>AVI-05: cuánto tiempo, desde que nace el aviso, se sigue reintentando.</summary>
    public int MaxRetryHours { get; set; } = 6;

    /// <summary>Cuánto espera la respuesta de n8n antes de contarla como fallo.</summary>
    public int RequestTimeoutSeconds { get; set; } = 10;

    /// <summary>La tarea de fondo. Las pruebas la apagan con <c>Notices:SenderEnabled</c> y llaman al servicio.</summary>
    public bool SenderEnabled { get; set; } = true;

    /// <summary>Cada cuántos segundos la tarea busca avisos que toca enviar.</summary>
    public int PollSeconds { get; set; } = 15;

    public int BatchSize { get; set; } = 20;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(WebhookUrl);

    public TimeSpan MaxRetry => TimeSpan.FromHours(Math.Max(1, MaxRetryHours));
}

/// <summary>AVI-08: lo que ve el administrador. <c>Status</c>: Pending, Sent, Failed o NotConfigured (pendiente y sin dirección). Nunca la dirección, el secreto ni el error.</summary>
public sealed record OrderNoticeDto(string Status, int Attempts, DateTime? LastAttemptAt, DateTime? SentAt);

/// <summary>Lo que se manda: el cuerpo exacto, la hora y la firma de esa hora. La dirección no viaja aquí: solo la conoce quien envía.</summary>
public sealed record WebhookMessage(Guid NoticeId, string Body, long Timestamp, string Signature);

/// <summary>Éxito si n8n respondió 2xx. <c>Error</c> es una categoría corta, sin dirección ni texto de excepciones.</summary>
public sealed record WebhookResult(bool Success, string? Error);

/// <summary>Envía un aviso a la dirección configurada. Nunca sigue redirecciones ni manda cookies.</summary>
public interface IWebhookSender
{
    Task<WebhookResult> SendAsync(WebhookMessage message, CancellationToken cancellationToken);
}

public interface IOrderNoticeStore
{
    /// <summary>Sin seguimiento de cambios.</summary>
    Task<OrderNotice?> FindByOrderAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Los pendientes que ya toca enviar, los más viejos primero.</summary>
    Task<IReadOnlyList<OrderNotice>> ListDueForUpdateAsync(DateTime nowUtc, int take, CancellationToken cancellationToken);

    /// <summary>Reclama el aviso antes de enviarlo: adelanta su próximo intento (un plazo de espera) solo si nadie más lo movió. Con dos instancias de la API, solo una lo envía a la vez; si cae, el plazo vence y se reintenta.</summary>
    Task<bool> TryClaimAsync(Guid noticeId, DateTime expectedNextAttemptAtUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IOrderNoticeService
{
    /// <summary>AVI-08: el estado del aviso de una orden. 404 <c>AVISO_NO_ENCONTRADO</c> si no tiene (orden de la web o inexistente).</summary>
    Task<OrderNoticeDto> GetStatusAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>AVI-05: envía los avisos que toca. Sin dirección configurada no envía ni cuenta intentos. Devuelve cuántos intentó.</summary>
    Task<int> SendDueAsync(CancellationToken cancellationToken);
}
