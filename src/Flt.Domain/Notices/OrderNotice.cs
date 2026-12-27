using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Flt.Domain.Notices;

/// <summary>Pending: falta enviarlo (o reintentar). Sent: n8n respondió con éxito. Failed: se agotó el tiempo de reintentos.</summary>
public enum NoticeStatus { Pending, Sent, Failed }

/// <summary>
/// 028.6: el aviso de «orden completada» que la API manda a n8n (patrón de bandeja de salida). Nace en la misma operación que marca el borrador del chatbot
/// como completado, y una tarea de fondo lo envía firmado. El cuerpo se guarda tal cual se enviará: nunca lleva datos personales, y cada reintento manda
/// el mismo cuerpo y el mismo <see cref="Id"/> para que n8n no escriba dos veces.
/// </summary>
public sealed class OrderNotice
{
    public const int MaxErrorLength = 60;

    // Para EF Core.
    private OrderNotice() { }

    /// <summary>El id del aviso (<c>noticeId</c> del webhook). Fijo en todos los reintentos.</summary>
    public Guid Id { get; private set; }

    /// <summary>Único: una orden tiene un solo aviso. Sin llave foránea: las órdenes y los borradores tienen su propia vida.</summary>
    public Guid OrderId { get; private set; }

    public Guid DraftId { get; private set; }
    public NoticeStatus Status { get; private set; }

    /// <summary>Envíos intentados (con respuesta o sin ella). No cuenta mientras no haya dirección configurada.</summary>
    public int Attempts { get; private set; }

    public DateTime NextAttemptAtUtc { get; private set; }
    public DateTime? LastAttemptAtUtc { get; private set; }

    /// <summary>Una categoría corta («HTTP 500», «Sin respuesta»): nunca la dirección, el secreto ni el texto de una excepción.</summary>
    public string? LastError { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? SentAtUtc { get; private set; }

    /// <summary>El JSON que viaja. Sin datos personales (AVI-03).</summary>
    public string PayloadJson { get; private set; } = "";

    public static OrderNotice Create(Guid id, Guid orderId, Guid draftId, string payloadJson, DateTime nowUtc)
        => new() { Id = id, OrderId = orderId, DraftId = draftId, PayloadJson = payloadJson, Status = NoticeStatus.Pending, NextAttemptAtUtc = nowUtc, CreatedAtUtc = nowUtc };

    public bool IsDueAt(DateTime nowUtc) => Status == NoticeStatus.Pending && NextAttemptAtUtc <= nowUtc;

    public void MarkSent(DateTime nowUtc)
    {
        Attempts++;
        LastAttemptAtUtc = nowUtc;
        LastError = null;
        SentAtUtc = nowUtc;
        Status = NoticeStatus.Sent;
    }

    /// <summary>Anota el intento fallido y decide: otro intento más tarde, o Failed si se agotó el tiempo. Devuelve el estado resultante.</summary>
    public NoticeStatus RegisterFailure(DateTime nowUtc, string error, TimeSpan maxRetry)
    {
        Attempts++;
        LastAttemptAtUtc = nowUtc;
        LastError = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
        if (NoticeRetryPolicy.NextAttempt(CreatedAtUtc, nowUtc, Attempts, maxRetry) is { } next)
        {
            NextAttemptAtUtc = next;
            Status = NoticeStatus.Pending;
        }
        else
        {
            Status = NoticeStatus.Failed;
        }

        return Status;
    }
}

/// <summary>AVI-05: espera creciente (1, 2, 4… minutos, hasta 60) durante un tiempo máximo desde que nació el aviso.</summary>
public static class NoticeRetryPolicy
{
    public static readonly TimeSpan DefaultMaxRetry = TimeSpan.FromHours(6);
    public static readonly TimeSpan BaseDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(60);

    /// <summary>La espera tras el intento número <paramref name="attempts"/> (1 = el primero).</summary>
    public static TimeSpan DelayAfter(int attempts)
    {
        // 2^(n-1) minutos; con más de 6 duplicaciones ya se pasa de la hora.
        var doublings = Math.Clamp(attempts - 1, 0, 6);
        var delay = TimeSpan.FromTicks(BaseDelay.Ticks << doublings);
        return delay < MaxDelay ? delay : MaxDelay;
    }

    /// <summary>Cuándo reintentar, o null si ya se agotó el tiempo. El último intento cae justo en el límite.</summary>
    public static DateTime? NextAttempt(DateTime createdAtUtc, DateTime failedAtUtc, int attempts, TimeSpan maxRetry)
    {
        var deadline = createdAtUtc + maxRetry;
        if (failedAtUtc >= deadline) return null;
        var next = failedAtUtc + DelayAfter(attempts);
        return next < deadline ? next : deadline;
    }
}

/// <summary>AVI-04: la firma del webhook. HMAC-SHA256 (hexadecimal) del texto «{hora}.{cuerpo}», con la hora en segundos UNIX.</summary>
public static class NoticeSignature
{
    public const string TimestampHeader = "X-Flt-Timestamp";
    public const string SignatureHeader = "X-Flt-Signature";
    public const string NoticeIdHeader = "X-Flt-Notice-Id";
    public const string Prefix = "sha256=";

    /// <summary>n8n rechaza lo más viejo (o más nuevo) que esto.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    public static string Compute(string secret, long timestamp, string body)
        => Prefix + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp.ToString(CultureInfo.InvariantCulture)}.{body}")));

    /// <summary>La firma coincide con el secreto, la hora y el cuerpo, y la hora no pasa de la tolerancia. Es lo que hace n8n.</summary>
    public static bool IsValid(string secret, long timestamp, string body, string? signature, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrEmpty(signature)) return false;
        if (Math.Abs(nowUtc.ToUnixTimeSeconds() - timestamp) > Tolerance.TotalSeconds) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Compute(secret, timestamp, body)), Encoding.UTF8.GetBytes(signature));
    }
}

/// <summary>AVI-03: el cuerpo del webhook. Solo estos campos; nunca nombre, teléfono, correo ni dirección.</summary>
public static class NoticePayload
{
    public const string EventName = "order.completed";
    public const string Channel = "Chatbot";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Build(Guid noticeId, Guid draftId, string orderNumber, string trackingCode, string type, DateTime? appointmentStartUtc, decimal? total, DateTime createdAtUtc)
    {
        AppointmentPart? appointment = null;
        if (appointmentStartUtc is { } start)
        {
            var local = DateTime.SpecifyKind(start, DateTimeKind.Utc).Add(SantoDomingoTime.Offset);
            appointment = new AppointmentPart(local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), local.ToString("HH:mm", CultureInfo.InvariantCulture));
        }

        var created = DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        return JsonSerializer.Serialize(new Body(noticeId, EventName, draftId, orderNumber, trackingCode, type, Channel, appointment, total, created), Options);
    }

    // El orden de estos campos es el del contrato. Agregar uno aquí es agregarlo al webhook: la prueba de la lista blanca lo avisa.
    private sealed record Body(Guid NoticeId, string Event, Guid DraftId, string OrderNumber, string TrackingCode, string Type, string Channel, AppointmentPart? Appointment, decimal? Total, string CreatedAt);

    private sealed record AppointmentPart(string Date, string Time);
}
