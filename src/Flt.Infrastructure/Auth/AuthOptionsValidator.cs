using Flt.Application.Auth;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Auth;

/// <summary>La API no arranca con una clave de firma floja. Los mensajes nunca incluyen la clave.</summary>
public sealed class AuthOptionsValidator : IValidateOptions<AuthOptions>
{
    public const int MinSigningKeyLength = 32;
    public const string PlaceholderMarker = "cambia-esto";

    /// <summary>1 en producción. Solo el E2E lo ensancha (no espera 30 s entre inicios de sesión); el tope atrapa errores de escritura.</summary>
    public const int MaxTotpWindowSteps = 120;

    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        var failures = new List<string>();
        var key = options.SigningKey;

        if (string.IsNullOrWhiteSpace(key))
            failures.Add("Auth:SigningKey es obligatoria (variable JWT_SIGNING_KEY del entorno).");
        else if (key.Length < MinSigningKeyLength)
            failures.Add($"Auth:SigningKey debe tener al menos {MinSigningKeyLength} caracteres.");
        else if (key.Contains(PlaceholderMarker, StringComparison.OrdinalIgnoreCase))
            failures.Add("Auth:SigningKey todavía tiene el valor de ejemplo. Cámbiala por una clave propia.");

        if (options.AccessTokenMinutes <= 0) failures.Add("Auth:AccessTokenMinutes debe ser mayor que 0.");
        if (options.RefreshTokenDays <= 0) failures.Add("Auth:RefreshTokenDays debe ser mayor que 0.");
        if (options.PendingMinutes <= 0) failures.Add("Auth:PendingMinutes debe ser mayor que 0.");
        if (options.TotpWindowSteps is < 0 or > MaxTotpWindowSteps) failures.Add($"Auth:TotpWindowSteps debe estar entre 0 y {MaxTotpWindowSteps}.");
        if (options.LockoutMaxAttempts <= 0) failures.Add("Auth:LockoutMaxAttempts debe ser mayor que 0.");
        if (options.LockoutMinutes <= 0) failures.Add("Auth:LockoutMinutes debe ser mayor que 0.");
        if (options.PasswordLink.LifetimeMinutes <= 0) failures.Add("Auth:PasswordLink:LifetimeMinutes debe ser mayor que 0.");
        if (options.PasswordLink.MaxPerHour <= 0) failures.Add("Auth:PasswordLink:MaxPerHour debe ser mayor que 0.");
        if (options.SessionCleanup.IntervalMinutes <= 0) failures.Add("Auth:SessionCleanup:IntervalMinutes debe ser mayor que 0.");
        if (options.SessionCleanup.RevokedRetentionDays < 0) failures.Add("Auth:SessionCleanup:RevokedRetentionDays no puede ser negativo.");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
