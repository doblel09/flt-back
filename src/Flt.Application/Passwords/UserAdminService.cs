using Flt.Domain;

namespace Flt.Application.Passwords;

public sealed class UserAdminService(IUserDirectory directory) : IUserAdminService
{
    public async Task<IReadOnlyList<UserListItemDto>> ListAsync(Guid currentUserId, CancellationToken cancellationToken)
        => (await directory.ListAsync(cancellationToken))
            .OrderBy(u => u.Role).ThenBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(u => ToItem(u, currentUserId))
            .ToList();

    public async Task<UserAdminResult> SetStatusAsync(Guid userId, bool isActive, Guid currentUserId, CancellationToken cancellationToken)
    {
        var user = await directory.FindAsync(userId, cancellationToken);
        if (user is null) return new UserAdminResult(UserAdminStatus.NotFound);

        // Activar a quien ya está activo (o desactivar a quien ya lo está) no cambia nada y no es un error.
        if (user.IsActive == isActive) return new UserAdminResult(UserAdminStatus.Ok, ToItem(user, currentUserId));

        if (!isActive && !UserDeactivationRule.CanDeactivate(user.Role))
            return new UserAdminResult(UserAdminStatus.AdministratorCannotBeDeactivated);

        var changed = await directory.SetActiveAsync(userId, isActive, cancellationToken);
        return changed is null
            ? new UserAdminResult(UserAdminStatus.NotFound)
            : new UserAdminResult(UserAdminStatus.Ok, ToItem(changed, currentUserId));
    }

    private static UserListItemDto ToItem(DirectoryUser u, Guid currentUserId)
        => new(u.Id, u.Name, u.Email, u.Role.ToString(), u.IsActive, u.Id == currentUserId);
}
