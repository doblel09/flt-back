using Flt.Application.Common;
using Flt.Application.Passwords;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Identity;

public sealed class PasswordAccounts(FltIdentityDbContext db, UserManager<User> users, IClock clock) : IPasswordAccounts
{
    public async Task<PasswordAccount?> FindActiveByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        return user is { IsActive: true } ? ToAccount(user) : null;
    }

    public async Task<PasswordAccount?> FindActiveByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        return user is { IsActive: true } ? ToAccount(user) : null;
    }

    public Task<string?> FindNameAsync(Guid userId, CancellationToken cancellationToken)
        => db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (string?)u.Name).SingleOrDefaultAsync(cancellationToken);

    public async Task<string?> CreateLinkTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is { IsActive: true } ? await users.GeneratePasswordResetTokenAsync(user) : null;
    }

    public async Task<(PasswordResetStatus Status, PasswordAccount? Account)> ResetPasswordAsync(
        string? token, string? newPassword, CancellationToken cancellationToken)
    {
        // Primero la contraseña: una débil no gasta el enlace (el sello de seguridad no cambia).
        if (string.IsNullOrEmpty(newPassword) || !PasswordPolicy.IsStrong(newPassword))
            return (PasswordResetStatus.WeakPassword, null);

        if (PasswordLinkTokens.ReadUserId(token) is not { } userId) return (PasswordResetStatus.InvalidLink, null);

        // Con seguimiento: Identity guarda al usuario con la contraseña y el sello de seguridad nuevos.
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not { IsActive: true }) return (PasswordResetStatus.InvalidLink, null);

        var result = await users.ResetPasswordAsync(user, token!.Trim(), newPassword);
        if (!result.Succeeded)
        {
            var weak = result.Errors.Any(e => e.Code.StartsWith("Password", StringComparison.Ordinal));
            return (weak ? PasswordResetStatus.WeakPassword : PasswordResetStatus.InvalidLink, null);
        }

        await ClearLockoutAsync(userId, cancellationToken);
        await UserSessions.RevokeAllAsync(db, userId, clock.UtcNow, cancellationToken);
        return (PasswordResetStatus.Reset, ToAccount(user));
    }

    private Task ClearLockoutAsync(Guid userId, CancellationToken cancellationToken)
        => db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.AccessFailedCount, 0)
            .SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null), cancellationToken);

    private static PasswordAccount ToAccount(User user) => new(user.Id, user.Email ?? "", user.Name);
}
