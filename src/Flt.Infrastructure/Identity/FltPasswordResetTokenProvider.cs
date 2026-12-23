using Flt.Application.Auth;
using Flt.Application.Common;
using Microsoft.AspNetCore.Identity;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// Reemplaza al proveedor de tokens de restablecimiento de Identity. El de fábrica mide el vencimiento con el reloj del
/// sistema; este usa <see cref="IClock"/> (así se prueba el vencimiento) y se apoya en la clave de firma de la API,
/// que ya persiste, en lugar del anillo de protección de datos, que se pierde al reemplazar el contenedor.
/// </summary>
public sealed class FltPasswordResetTokenProvider(AuthOptions options, IClock clock) : IUserTwoFactorTokenProvider<User>
{
    public const string Name = "FltPasswordReset";
    private const string Purpose = "ResetPassword";

    public Task<bool> CanGenerateTwoFactorTokenAsync(UserManager<User> manager, User user) => Task.FromResult(false);

    public async Task<string> GenerateAsync(string purpose, UserManager<User> manager, User user)
    {
        if (purpose != Purpose) throw new InvalidOperationException("Este proveedor solo genera tokens para crear la contraseña.");
        var stamp = await manager.GetSecurityStampAsync(user) ?? "";
        return PasswordLinkTokens.Create(options.SigningKey!, user.Id, stamp, clock.UtcNow);
    }

    public async Task<bool> ValidateAsync(string purpose, string token, UserManager<User> manager, User user)
    {
        if (purpose != Purpose) return false;
        var stamp = await manager.GetSecurityStampAsync(user) ?? "";
        return PasswordLinkTokens.IsValid(options.SigningKey!, token, user.Id, stamp, clock.UtcNow, options.PasswordLink.Lifetime);
    }
}
