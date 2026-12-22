using Flt.Application.Comun;
using Flt.Application.Salud;
using Flt.Infrastructure.Identidad;
using Flt.Infrastructure.Persistencia;
using Flt.Infrastructure.Tiempo;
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

        services.AddDbContext<FltDbContext>(o => o.UseNpgsql(connectionString, FltDbContext.ConfigurarNpgsql));
        services.AddDbContext<FltIdentityDbContext>(o => o.UseNpgsql(connectionString, FltIdentityDbContext.ConfigurarNpgsql));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<IBaseDatosSonda, BaseDatosSonda>();
        return services;
    }
}
