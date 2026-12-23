using Flt.Application.Common;
using Flt.Application.Health;
using Flt.Infrastructure.Clock;
using Flt.Infrastructure.Identity;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
        return services;
    }
}
