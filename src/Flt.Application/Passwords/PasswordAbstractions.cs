using Flt.Domain;

namespace Flt.Application.Passwords;

public sealed record PasswordAccount(Guid Id, string Email, string Name);

public enum PasswordResetStatus { Reset, InvalidLink, WeakPassword }

/// <summary>Cuentas y enlaces de contraseña (ASP.NET Identity). El token se calcula; nunca se guarda.</summary>
public interface IPasswordAccounts
{
    /// <summary>La cuenta activa de ese correo, o null si no existe o está inactiva.</summary>
    Task<PasswordAccount?> FindActiveByEmailAsync(string email, CancellationToken cancellationToken);

    Task<PasswordAccount?> FindActiveByIdAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Nombre de la cuenta esté o no activa, para saludar en un aviso. Null si ya no existe.</summary>
    Task<string?> FindNameAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Genera el token del enlace al momento de enviar. Null si la cuenta no existe o está inactiva.</summary>
    Task<string?> CreateLinkTokenAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Valida el token y la contraseña, guarda la nueva, cierra todas las sesiones de la cuenta y limpia su bloqueo.
    /// Una contraseña débil no gasta el enlace.
    /// </summary>
    Task<(PasswordResetStatus Status, PasswordAccount? Account)> ResetPasswordAsync(string? token, string? newPassword, CancellationToken cancellationToken);
}

public enum PasswordResult { Ok, InvalidLink, WeakPassword, PasswordsDoNotMatch }

public interface IPasswordService
{
    /// <summary>Siempre termina igual, exista o no la cuenta: no revela qué correos tienen cuenta.</summary>
    Task RequestLinkAsync(string? email, CancellationToken cancellationToken);

    Task<PasswordResult> SetPasswordAsync(SetPasswordRequest request, CancellationToken cancellationToken);
}

public sealed record DirectoryUser(Guid Id, string Name, string Email, Role Role, bool IsActive);

/// <summary>Los usuarios del panel para el administrador.</summary>
public interface IUserDirectory
{
    Task<IReadOnlyList<DirectoryUser>> ListAsync(CancellationToken cancellationToken);

    Task<DirectoryUser?> FindAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Cambia el estado. Al desactivar, cierra todas sus sesiones. Devuelve el usuario ya cambiado.</summary>
    Task<DirectoryUser?> SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken);
}

public enum UserAdminStatus { Ok, NotFound, AdministratorCannotBeDeactivated }

public sealed record UserAdminResult(UserAdminStatus Status, UserListItemDto? User = null);

public interface IUserAdminService
{
    Task<IReadOnlyList<UserListItemDto>> ListAsync(Guid currentUserId, CancellationToken cancellationToken);

    Task<UserAdminResult> SetStatusAsync(Guid userId, bool isActive, Guid currentUserId, CancellationToken cancellationToken);
}
