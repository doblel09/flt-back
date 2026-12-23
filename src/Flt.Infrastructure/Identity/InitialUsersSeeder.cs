using Flt.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// USR-05: crea los roles y los tres usuarios iniciales. Se puede repetir: si el correo ya existe,
/// no cambia nada (ni el nombre, ni el estado, ni la contraseña).
/// </summary>
public sealed class InitialUsersSeeder(
    UserManager<User> users, RoleManager<IdentityRole<Guid>> roles, IOptions<InitialUsersOptions> options)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var settings = options.Value;

        foreach (var role in Enum.GetValues<Role>())
            if (!await roles.RoleExistsAsync(role.ToString()))
                Check(await roles.CreateAsync(new IdentityRole<Guid>(role.ToString())), $"el rol {role}");

        await EnsureAsync(Role.Administrator, settings.Administrator, settings.DefaultPassword!);
        await EnsureAsync(Role.Technician, settings.Technician, settings.DefaultPassword!);
        await EnsureAsync(Role.Salesperson, settings.Salesperson, settings.DefaultPassword!);
    }

    private async Task EnsureAsync(Role role, InitialUserOptions settings, string password)
    {
        var email = settings.Email!.Trim();
        if (await users.FindByEmailAsync(email) is not null)
            return;

        var user = new User { UserName = email, Email = email, Name = settings.Name, Role = role, IsActive = true };
        Check(await users.CreateAsync(user, password), $"el usuario {role}");
        Check(await users.AddToRoleAsync(user, role.ToString()), $"el rol de {role}");
    }

    // Los errores de Identity no incluyen la contraseña; aun así solo se listan sus códigos.
    private static void Check(IdentityResult result, string what)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException($"No se pudo crear {what}: {string.Join(", ", result.Errors.Select(e => e.Code))}.");
    }
}
