using Flt.Application.Health;
using Microsoft.Extensions.DependencyInjection;

namespace Flt.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddFltApplication(this IServiceCollection services)
    {
        services.AddScoped<IHealthService, HealthService>();
        return services;
    }
}
