using Flt.Application.Auth;
using Flt.Infrastructure.Identity;

namespace Flt.Api.Auth;

/// <summary>Borra las sesiones vencidas al arrancar y después cada cierto tiempo (Auth:SessionCleanup).</summary>
public sealed class SessionCleanupService(IServiceScopeFactory scopes, AuthOptions options, ILogger<SessionCleanupService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.SessionCleanup.Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<SessionCleaner>().PurgeAsync(stoppingToken);
                if (deleted > 0) logger.LogInformation("Se borraron {Count} sesiones vencidas.", deleted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Una vuelta fallida no tumba la API: se reintenta en la siguiente.
                logger.LogError(exception, "No se pudo limpiar las sesiones vencidas.");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try { return await timer.WaitForNextTickAsync(stoppingToken); }
        catch (OperationCanceledException) { return false; }
    }
}
