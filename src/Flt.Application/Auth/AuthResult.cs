using Flt.Application.Common;

namespace Flt.Application.Auth;

public enum AuthError
{
    InvalidCredentials,
    LockedOut,
    InvalidCode,
    InvalidSession,
    SecondStepAlreadyActive,
}

public readonly record struct AuthResult<T>
{
    public T? Value { get; }
    public AuthError? Error { get; }
    public bool Succeeded => Error is null;

    private AuthResult(T? value, AuthError? error) => (Value, Error) = (value, error);

    public static AuthResult<T> Ok(T value) => new(value, null);

    public static AuthResult<T> Fail(AuthError error) => new(default, error);
}

public static class AuthErrors
{
    /// <summary>Código fijo y mensaje en español para cada error.</summary>
    public static ErrorDto ToDto(this AuthError error, AuthOptions options) => error switch
    {
        AuthError.InvalidCredentials => new(ErrorCodes.InvalidCredentials, "El correo o la contraseña son incorrectos."),
        AuthError.LockedOut => new(ErrorCodes.AccountLocked,
            $"Demasiados intentos fallidos. Tu cuenta está bloqueada por {options.LockoutMinutes} minutos."),
        AuthError.InvalidCode => new(ErrorCodes.InvalidCode, "El código no es válido. Revisa tu app autenticadora e inténtalo de nuevo."),
        AuthError.InvalidSession => new(ErrorCodes.InvalidSession, "Tu sesión no es válida o expiró. Inicia sesión de nuevo."),
        AuthError.SecondStepAlreadyActive => new(ErrorCodes.SecondStepAlreadyActive, "El segundo paso ya está activado en tu cuenta."),
        _ => throw new ArgumentOutOfRangeException(nameof(error)),
    };
}
