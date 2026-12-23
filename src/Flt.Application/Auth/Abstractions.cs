using Flt.Application.Users;
using Flt.Domain;

namespace Flt.Application.Auth;

public enum CredentialStatus { Invalid, LockedOut, Valid }

public sealed record PasswordCheck(CredentialStatus Status, Guid UserId = default, bool HasSecondStep = false);

public sealed record PendingUserCheck(CredentialStatus Status, bool HasSecondStep = false);

public enum CodeStatus { Invalid, LockedOut, Valid }

/// <summary>Usuarios y credenciales (ASP.NET Identity). Lleva la cuenta de intentos fallidos y el bloqueo.</summary>
public interface IUserAuthenticator
{
    /// <summary>Revisa correo y contraseña. Un usuario inactivo cuenta como inválido.</summary>
    Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>El usuario del paso intermedio: sigue activo y sin bloqueo.</summary>
    Task<PendingUserCheck> CheckPendingUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Crea una clave nueva para la app autenticadora. Null si el usuario ya no existe o está inactivo.</summary>
    Task<EnrollmentDto?> StartEnrollmentAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Valida un código (un intervalo solo se usa una vez). Los fallos cuentan para el bloqueo;
    /// un código bueno reinicia la cuenta y, en el alta, activa el segundo paso.
    /// </summary>
    Task<CodeStatus> VerifyCodeAsync(Guid userId, string code, bool enrolling, CancellationToken cancellationToken);

    Task<UserDto?> FindActiveUserAsync(Guid userId, CancellationToken cancellationToken);
}

public interface ISessionStore
{
    Task AddAsync(Session session, CancellationToken cancellationToken);

    /// <summary>Busca por el hash del refresh token vigente o del que acaba de ser reemplazado.</summary>
    Task<Session?> FindByRefreshHashAsync(string refreshTokenHash, CancellationToken cancellationToken);

    Task<Session?> FindAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Guarda los cambios. False si otra petición cambió la sesión en medio (conflicto).</summary>
    Task<bool> SaveAsync(CancellationToken cancellationToken);
}

/// <summary>Se consulta en cada petición: es lo que permite cortar una sesión de inmediato.</summary>
public interface ISessionValidator
{
    Task<bool> IsValidAsync(Guid sessionId, Guid userId, string role, CancellationToken cancellationToken);
}

public sealed record IssuedToken(string Value, DateTimeOffset ExpiresAt);

public sealed record RefreshTokenPair(string Token, string Hash);

public interface ITokenService
{
    IssuedToken CreateAccessToken(UserDto user, Guid sessionId, DateTimeOffset now);

    IssuedToken CreatePendingToken(Guid userId, DateTimeOffset now);

    /// <summary>El usuario del paso intermedio, o null si el token es falso, ajeno o venció.</summary>
    Task<Guid?> ReadPendingTokenAsync(string? token, DateTimeOffset now);

    RefreshTokenPair NewRefreshToken();

    string HashRefreshToken(string token);
}
