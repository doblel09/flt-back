namespace Flt.Application.Auth;

/// <summary>Inicio de sesión. Todo sale de la sección `Auth`; la clave de firma, solo del entorno.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Clave con la que se firman los tokens. Viene de JWT_SIGNING_KEY; nunca del repositorio.</summary>
    public string? SigningKey { get; set; }

    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;

    /// <summary>Cuánto dura el paso entre la contraseña y el código.</summary>
    public int PendingMinutes { get; set; } = 5;

    /// <summary>Intervalos de 30 segundos que se aceptan antes y después del actual.</summary>
    public int TotpWindowSteps { get; set; } = 1;

    public int LockoutMaxAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;

    /// <summary>Solo se apaga en desarrollo local sin HTTPS.</summary>
    public bool SecureCookies { get; set; } = true;

    public SessionCleanupOptions SessionCleanup { get; set; } = new();

    public PasswordLinkOptions PasswordLink { get; set; } = new();

    public TimeSpan AccessLifetime => TimeSpan.FromMinutes(AccessTokenMinutes);
    public TimeSpan RefreshLifetime => TimeSpan.FromDays(RefreshTokenDays);
    public TimeSpan PendingLifetime => TimeSpan.FromMinutes(PendingMinutes);
    public TimeSpan LockoutDuration => TimeSpan.FromMinutes(LockoutMinutes);
}

/// <summary>El enlace para crear la contraseña (005).</summary>
public sealed class PasswordLinkOptions
{
    /// <summary>Cuánto vale el enlace desde que se genera, que es al enviar el correo.</summary>
    public int LifetimeMinutes { get; set; } = 60;

    /// <summary>Solicitudes que se aceptan por cuenta en una hora.</summary>
    public int MaxPerHour { get; set; } = 3;

    public TimeSpan Lifetime => TimeSpan.FromMinutes(LifetimeMinutes);
}

public sealed class SessionCleanupOptions
{
    public bool Enabled { get; set; } = true;
    public int IntervalMinutes { get; set; } = 60;

    /// <summary>Cuánto se conserva una sesión revocada antes de borrarla.</summary>
    public int RevokedRetentionDays { get; set; } = 1;

    public TimeSpan Interval => TimeSpan.FromMinutes(IntervalMinutes);
    public TimeSpan RevokedRetention => TimeSpan.FromDays(RevokedRetentionDays);
}
