using System.Net;
using Flt.Application.Users;
using Flt.Domain;
using Flt.Infrastructure.Identity;
using Flt.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.IntegrationTests.Identity;

/// <summary>USR-05: el sistema crea los usuarios iniciales.</summary>
public class InitialUsersTests
{
    private static async Task Seed(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<InitialUsersSeeder>().SeedAsync();
    }

    private static async Task<List<User>> AllUsers(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FltIdentityDbContext>().Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync();
    }

    [Fact]
    public async Task On_an_empty_database_it_creates_three_users_one_per_role_with_the_configured_emails()
    {
        using var factory = new ApiFactory();

        await Seed(factory);

        var users = await AllUsers(factory);
        Assert.Equal(3, users.Count);
        Assert.Equal(Role.Administrator, users.Single(u => u.Email == ApiFactory.AdministratorEmail).Role);
        Assert.Equal(Role.Technician, users.Single(u => u.Email == ApiFactory.TechnicianEmail).Role);
        Assert.Equal(Role.Salesperson, users.Single(u => u.Email == ApiFactory.SalespersonEmail).Role);
    }

    [Fact]
    public async Task Running_it_twice_does_not_duplicate_users()
    {
        using var factory = new ApiFactory();

        await Seed(factory);
        await Seed(factory);

        Assert.Equal(3, (await AllUsers(factory)).Count);
    }

    [Fact]
    public async Task Running_it_again_does_not_change_the_data_of_an_existing_user()
    {
        using var factory = new ApiFactory();
        await Seed(factory);
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var technician = (await manager.FindByEmailAsync(ApiFactory.TechnicianEmail))!;
            technician.Name = "Nombre cambiado";
            technician.IsActive = false;
            await manager.UpdateAsync(technician);
        }

        await Seed(factory);

        var after = (await AllUsers(factory)).Single(u => u.Email == ApiFactory.TechnicianEmail);
        Assert.Equal("Nombre cambiado", after.Name);
        Assert.False(after.IsActive);
    }

    [Fact]
    public async Task Created_users_are_active_have_one_role_and_store_a_hash_not_the_password()
    {
        using var factory = new ApiFactory();
        await Seed(factory);

        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        foreach (var user in await AllUsers(factory))
        {
            Assert.True(user.IsActive);
            Assert.False(string.IsNullOrEmpty(user.Name));
            Assert.NotNull(user.PasswordHash);
            Assert.DoesNotContain(ApiFactory.DefaultPassword, user.PasswordHash);
            var roles = await manager.GetRolesAsync((await manager.FindByIdAsync(user.Id.ToString()))!);
            Assert.Equal([user.Role.ToString()], roles);
        }
    }

    [Fact]
    public async Task The_default_password_is_valid_for_the_three_users()
    {
        using var factory = new ApiFactory();
        await Seed(factory);

        using var scope = factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        foreach (var email in new[] { ApiFactory.AdministratorEmail, ApiFactory.TechnicianEmail, ApiFactory.SalespersonEmail })
            Assert.True(await manager.CheckPasswordAsync((await manager.FindByEmailAsync(email))!, ApiFactory.DefaultPassword));
    }

    [Fact]
    public async Task A_changed_password_survives_running_it_again_and_the_default_stops_working()
    {
        using var factory = new ApiFactory();
        await Seed(factory);
        const string newPassword = "Otra-Clave-Nueva-77#";
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var admin = (await manager.FindByEmailAsync(ApiFactory.AdministratorEmail))!;
            Assert.True((await manager.RemovePasswordAsync(admin)).Succeeded);
            Assert.True((await manager.AddPasswordAsync(admin, newPassword)).Succeeded);
        }

        await Seed(factory);

        using var check = factory.Services.CreateScope();
        var checkManager = check.ServiceProvider.GetRequiredService<UserManager<User>>();
        var after = (await checkManager.FindByEmailAsync(ApiFactory.AdministratorEmail))!;
        Assert.True(await checkManager.CheckPasswordAsync(after, newPassword));
        Assert.False(await checkManager.CheckPasswordAsync(after, ApiFactory.DefaultPassword));
    }

    [Fact]
    public async Task A_user_maps_to_a_UserDto_without_exposing_the_entity()
    {
        using var factory = new ApiFactory();
        await Seed(factory);

        var dto = (await AllUsers(factory)).Single(u => u.Email == ApiFactory.SalespersonEmail).ToDto();

        Assert.Equal(new UserDto(dto.Id, dto.Name, ApiFactory.SalespersonEmail, "Salesperson", true), dto);
        Assert.NotEqual(Guid.Empty, dto.Id);
    }

    [Theory]
    [InlineData("POST", "/v1/auth/register")]
    [InlineData("POST", "/register")]
    [InlineData("GET", "/Identity/Account/Register")]
    [InlineData("POST", "/v1/users")]
    public async Task There_is_no_registration_route(string method, string path)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void No_registered_endpoint_mentions_registration()
    {
        using var factory = new ApiFactory();

        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText ?? "").ToList();

        Assert.NotEmpty(routes);
        Assert.DoesNotContain(routes, r => r.Contains("register", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("InitialUsers:DefaultPassword")]
    [InlineData("InitialUsers:Administrator:Email")]
    public void Without_the_initial_users_settings_the_api_does_not_start_and_never_prints_the_password(string missingKey)
    {
        using var factory = new ApiFactory(configure: s => s[missingKey] = null);

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var text = string.Join(" | ", Flatten(error).Select(e => e.Message));
        Assert.Contains(missingKey, text);
        Assert.DoesNotContain(ApiFactory.DefaultPassword, text);
    }

    private static IEnumerable<Exception> Flatten(Exception e)
    {
        for (var current = e; current is not null; current = current.InnerException) yield return current;
    }
}
