using Flt.Application.Salud;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddFltApplication(this IServiceCollection services)
    {
        services.AddScoped<ISaludService, SaludService>();
        return services;
    }
}
