using Flt.Application.Files;

namespace Flt.Api.Files;

/// <summary>Borra las fotos sin orden de más de 24 horas, al arrancar y cada cierto tiempo (IMG-05).</summary>
public sealed class OrphanFileCleanupService(IServiceScopeFactory scopes, StorageOptions options, ILogger<OrphanFileCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.OrphanCleanupIntervalMinutes)));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<IFileService>().DeleteOrphansAsync(stoppingToken);
                if (deleted > 0) logger.LogInformation("Se borraron {Count} fotos sin orden.", deleted);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "No se pudo limpiar las fotos sin orden.");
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
