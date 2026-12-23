using Flt.Domain;

namespace Flt.Application.Emails;

public enum SmtpSecurity
{
    /// <summary>Sin cifrado (el buzón local).</summary>
    None,

    /// <summary>Empieza sin cifrar y sube a TLS (puerto 587, por ejemplo Gmail).</summary>
    StartTls,

    /// <summary>TLS desde el inicio (puerto 465).</summary>
    SslOnConnect,
}

/// <summary>Valores de «Emails:*». Por omisión apuntan al buzón local (Mailpit); los reales salen del entorno.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Emails";

    /// <summary>Intentos en total: el primero más 5 reintentos.</summary>
    public int MaxAttempts { get; set; } = 6;

    /// <summary>
    /// Espera, en minutos, tras el primer, segundo… intento fallido. Null: la de <see cref="DefaultRetryDelaysMinutes"/>.
    /// (No lleva valor inicial: al leer la configuración, un arreglo con valores se amplía en vez de reemplazarse.)
    /// </summary>
    public int[]? RetryDelaysMinutes { get; set; }

    public static readonly int[] DefaultRetryDelaysMinutes = [1, 5, 15, 60, 240];

    public int[] EffectiveRetryDelaysMinutes => RetryDelaysMinutes ?? DefaultRetryDelaysMinutes;

    public DispatchOptions Dispatch { get; set; } = new();

    public SmtpOptions Smtp { get; set; } = new();

    public EmailRetryPolicy RetryPolicy => new(MaxAttempts, EffectiveRetryDelaysMinutes.Select(m => TimeSpan.FromMinutes(m)).ToArray());

    public sealed class DispatchOptions
    {
        /// <summary>Las pruebas lo apagan y llaman al despachador a mano.</summary>
        public bool Enabled { get; set; } = true;

        public int IntervalSeconds { get; set; } = 10;

        /// <summary>Cuánto se reserva un correo mientras se envía; si la API muere a medias, se reintenta después.</summary>
        public int ClaimLeaseMinutes { get; set; } = 5;

        public int BatchSize { get; set; } = 20;

        public TimeSpan Interval => TimeSpan.FromSeconds(IntervalSeconds);

        public TimeSpan ClaimLease => TimeSpan.FromMinutes(ClaimLeaseMinutes);
    }

    public sealed class SmtpOptions
    {
        public string Host { get; set; } = "localhost";

        public int Port { get; set; } = 1025;

        public SmtpSecurity Security { get; set; } = SmtpSecurity.None;

        public string? User { get; set; }

        /// <summary>Solo del entorno (EMAIL_SMTP_PASSWORD). Nunca se guarda en el repositorio.</summary>
        public string? Password { get; set; }

        /// <summary>Remitente. Con Gmail debe ser la misma cuenta de <see cref="User"/>.</summary>
        public string From { get; set; } = "no-responder@flt.example";
    }
}
