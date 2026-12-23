using System.Security.Cryptography;
using System.Text;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// El token del enlace «crear contraseña» (USR-07). No se guarda en ningún lado: es <c>usuario.momento.firma</c>, donde la
/// firma (HMAC) cubre al usuario, el momento y el sello de seguridad actual de la cuenta. Por eso:
/// vence solo (el momento), se invalida al guardar la contraseña (el sello cambia) y nadie lo puede inventar (la clave).
/// </summary>
public static class PasswordLinkTokens
{
    /// <summary>Tolerancia para relojes algo desfasados entre quien lo generó y quien lo valida.</summary>
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(1);

    public static string Create(string signingKey, Guid userId, string securityStamp, DateTimeOffset issuedAt)
    {
        var seconds = issuedAt.ToUnixTimeSeconds();
        return $"{userId:N}.{seconds}.{Base64Url(Sign(signingKey, userId, seconds, securityStamp))}";
    }

    /// <summary>El usuario que nombra el token (sin comprobar nada más), o null si no tiene la forma esperada.</summary>
    public static Guid? ReadUserId(string? token)
        => TryParse(token, out var userId, out _, out _) ? userId : null;

    public static bool IsValid(string signingKey, string? token, Guid userId, string securityStamp, DateTimeOffset now, TimeSpan lifetime)
    {
        if (!TryParse(token, out var tokenUser, out var seconds, out var mac) || tokenUser != userId) return false;

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (issuedAt > now + ClockSkew || now - issuedAt > lifetime) return false;

        return CryptographicOperations.FixedTimeEquals(Sign(signingKey, userId, seconds, securityStamp), mac);
    }

    private static byte[] Sign(string signingKey, Guid userId, long seconds, string securityStamp)
    {
        // Una clave derivada para este uso: la de firma de sesiones no se usa directamente.
        var key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(signingKey), "flt-password-link-v1"u8);
        return HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{userId:N}|{seconds}|{securityStamp}"));
    }

    private static bool TryParse(string? token, out Guid userId, out long seconds, out byte[] mac)
    {
        userId = default;
        seconds = 0;
        mac = [];
        var parts = token?.Trim().Split('.');
        if (parts is not { Length: 3 }) return false;
        if (!Guid.TryParseExact(parts[0], "N", out userId)) return false;
        if (!long.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out seconds)) return false;
        if (seconds is < 0 or > 253402300799) return false; // dentro del rango de fechas
        return TryFromBase64Url(parts[2], out mac);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryFromBase64Url(string text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length == 0) return false;
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
