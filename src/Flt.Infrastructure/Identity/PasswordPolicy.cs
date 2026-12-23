namespace Flt.Infrastructure.Identity;

/// <summary>Política de contraseñas. La usan Identity y la validación de la contraseña por defecto.</summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;

    /// <summary>Texto de los archivos .env.example: si llega a producción, es un error.</summary>
    public const string PlaceholderMarker = "cambia-esto";

    public static bool IsStrong(string password)
        => password.Length >= MinLength
           && password.Any(char.IsUpper)
           && password.Any(char.IsLower)
           && password.Any(char.IsDigit)
           && password.Any(c => !char.IsLetterOrDigit(c));
}
