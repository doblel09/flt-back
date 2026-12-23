using Flt.Application.Users;

namespace Flt.Infrastructure.Identity;

public static class UserMapping
{
    public static UserDto ToDto(this User user)
        => new(user.Id, user.Name, user.Email ?? "", user.Role.ToString(), user.IsActive);
}
