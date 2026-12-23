using Flt.Application.Auth;
using Flt.Application.Common;
using Flt.Application.Users;
using Flt.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// Contraseñas, bloqueo y segundo paso. El bloqueo y la reserva del intervalo TOTP se hacen con
/// actualizaciones directas a la base (atómicas), no con leer-modificar-guardar: dos peticiones a la vez
/// no pueden ganar las dos.
/// </summary>
public sealed class UserAuthenticator(
    FltIdentityDbContext db, UserManager<User> users, IClock clock, AuthOptions options) : IUserAuthenticator
{
    private const string Issuer = "FLT Technologies";

    public async Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken cancellationToken)
    {
        // Con seguimiento: UserManager puede necesitar guardar el usuario (por ejemplo, al renovar el hash).
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            // Mismo trabajo que con un usuario real, para que el tiempo no delate qué correos existen.
            users.PasswordHasher.HashPassword(new User(), password);
            return new PasswordCheck(CredentialStatus.Invalid);
        }

        if (IsLockedOut(user)) return new PasswordCheck(CredentialStatus.LockedOut);

        if (!await users.CheckPasswordAsync(user, password))
        {
            await RegisterFailureAsync(user.Id, cancellationToken);
            return new PasswordCheck(CredentialStatus.Invalid);
        }

        // Contraseña buena pero cuenta inactiva: igual que una contraseña mala, sin contar el intento.
        if (!user.IsActive) return new PasswordCheck(CredentialStatus.Invalid);

        // La contraseña sola no reinicia el contador: solo un inicio de sesión completo lo hace.
        return new PasswordCheck(CredentialStatus.Valid, user.Id, user.TwoFactorEnabled);
    }

    public async Task<PendingUserCheck> CheckPendingUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(userId, cancellationToken);
        if (user is null || !user.IsActive) return new PendingUserCheck(CredentialStatus.Invalid);
        if (IsLockedOut(user)) return new PendingUserCheck(CredentialStatus.LockedOut);
        return new PendingUserCheck(CredentialStatus.Valid, user.TwoFactorEnabled);
    }

    public async Task<EnrollmentDto?> StartEnrollmentAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Con seguimiento: ResetAuthenticatorKeyAsync guarda el usuario con su sello de seguridad nuevo.
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive) return null;

        await users.ResetAuthenticatorKeyAsync(user);
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key)) return null;

        var label = Uri.EscapeDataString(Issuer) + ":" + Uri.EscapeDataString(user.Email ?? user.UserName ?? "");
        var uri = $"otpauth://totp/{label}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits={Totp.Digits}&period={Totp.StepSeconds}";
        return new EnrollmentDto(key, uri);
    }

    public async Task<CodeStatus> VerifyCodeAsync(Guid userId, string code, bool enrolling, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(userId, cancellationToken);
        if (user is null || !user.IsActive) return CodeStatus.Invalid;
        if (IsLockedOut(user)) return CodeStatus.LockedOut;
        if (user.TwoFactorEnabled == enrolling) return await FailAsync(userId, cancellationToken);

        var secret = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(secret)) return await FailAsync(userId, cancellationToken);

        var step = Totp.FindMatchingStep(Totp.DecodeKey(secret), code, clock.UtcNow, options.TotpWindowSteps, user.LastTotpStep);
        if (step is null) return await FailAsync(userId, cancellationToken);

        return await TryReserveStepAsync(userId, step.Value, enableSecondStep: enrolling, cancellationToken)
            ? CodeStatus.Valid
            : await FailAsync(userId, cancellationToken);
    }

    /// <summary>
    /// Gasta el intervalo y reinicia la cuenta en una sola sentencia condicionada en la base: si el intervalo no es
    /// posterior al último usado (otra petición lo gastó antes), no cambia nada y devuelve false. Es lo que impide
    /// que dos peticiones a la vez con el mismo código abran dos sesiones.
    /// </summary>
    public async Task<bool> TryReserveStepAsync(Guid userId, long step, bool enableSecondStep, CancellationToken cancellationToken)
    {
        var query = db.Users.Where(u => u.Id == userId && (u.LastTotpStep == null || u.LastTotpStep < step));
        var changed = enableSecondStep
            ? await query.ExecuteUpdateAsync(s => s
                .SetProperty(u => u.LastTotpStep, step)
                .SetProperty(u => u.TwoFactorEnabled, true)
                .SetProperty(u => u.AccessFailedCount, 0)
                .SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null), cancellationToken)
            : await query.ExecuteUpdateAsync(s => s
                .SetProperty(u => u.LastTotpStep, step)
                .SetProperty(u => u.AccessFailedCount, 0)
                .SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null), cancellationToken);
        return changed == 1;
    }

    public async Task<UserDto?> FindActiveUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await FindByIdAsync(userId, cancellationToken);
        return user is { IsActive: true } ? user.ToDto() : null;
    }

    // --- internos -----------------------------------------------------------------------------------------

    private Task<User?> FindByIdAsync(Guid userId, CancellationToken cancellationToken)
        => db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);

    private bool IsLockedOut(User user) => user.LockoutEnd is { } end && end > clock.UtcNow;

    private async Task<CodeStatus> FailAsync(Guid userId, CancellationToken cancellationToken)
    {
        await RegisterFailureAsync(userId, cancellationToken);
        return CodeStatus.Invalid;
    }

    /// <summary>Suma un intento fallido; al llegar al máximo bloquea la cuenta y empieza la cuenta de nuevo.</summary>
    private async Task RegisterFailureAsync(Guid userId, CancellationToken cancellationToken)
    {
        await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount + 1), cancellationToken);

        var lockedUntil = clock.UtcNow + options.LockoutDuration;
        var max = options.LockoutMaxAttempts;
        await db.Users.Where(u => u.Id == userId && u.AccessFailedCount >= max)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.LockoutEnd, (DateTimeOffset?)lockedUntil)
                .SetProperty(u => u.AccessFailedCount, 0), cancellationToken);
    }
}
