using Flt.Application.Orders;

namespace Flt.Api.Orders;

/// <summary>SEG-08: borra los datos de las órdenes cerradas o canceladas hace 60 días, al arrancar y una vez al día. Las pruebas la apagan con Privacy:ErasureEnabled y llaman a IPrivacyService.</summary>
public sealed class DataErasureService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<DataErasureService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hours = Math.Max(1, configuration.GetValue("Privacy:ErasureIntervalHours", 24));
        using var timer = new PeriodicTimer(TimeSpan.FromHours(hours));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var erased = await scope.ServiceProvider.GetRequiredService<IPrivacyService>().EraseExpiredAsync(stoppingToken);
                if (erased > 0) logger.LogInformation("Se borraron los datos de {Count} órdenes vencidas.", erased);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "No se pudo correr el borrado diario de datos.");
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
