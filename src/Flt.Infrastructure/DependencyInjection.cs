using Flt.Application.Common;
using Flt.Application.Health;
using Flt.Infrastructure.Clock;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddFltInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Flt")
            ?? throw new InvalidOperationException("Falta la cadena de conexión ConnectionStrings:Flt.");

        services.AddDbContext<FltDbContext>(o => o.UseNpgsql(connectionString, FltDbContext.ConfigureNpgsql));
        services.AddDbContext<FltIdentityDbContext>(o => o.UseNpgsql(connectionString, FltIdentityDbContext.ConfigureNpgsql));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<IDatabaseProbe, DatabaseProbe>();

        // AddIdentityCore: sin páginas ni rutas de registro (USR-05).
        services.AddIdentityCore<User>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = PasswordPolicy.MinLength;
                o.Password.RequireDigit = o.Password.RequireLowercase = o.Password.RequireUppercase = o.Password.RequireNonAlphanumeric = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<FltIdentityDbContext>();

        services.AddSingleton<IValidateOptions<InitialUsersOptions>, InitialUsersOptionsValidator>();
        services.AddOptions<InitialUsersOptions>()
            .Bind(configuration.GetSection(InitialUsersOptions.SectionName))
            .ValidateOnStart();
        services.AddScoped<InitialUsersSeeder>();
        return services;
    }
}
