using Flt.Application.Orders;

namespace Flt.Api.Orders;

/// <summary>
/// TIE-07: libera lo que no se recoge. Cada <c>Store:ReleaseIntervalMinutes</c> (15 por omisión) y al arrancar, cancela las órdenes de tienda
/// pendientes cuya hora de recogida pasó hace 48 horas o más. Las pruebas la apagan con <c>Store:ReleaseEnabled</c> y llaman a <see cref="IStoreOrderService"/>.
/// </summary>
public sealed class StoreReleaseService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<StoreReleaseService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = Math.Max(1, configuration.GetValue("Store:ReleaseIntervalMinutes", 15));
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var released = await scope.ServiceProvider.GetRequiredService<IStoreOrderService>().ReleaseDueAsync(stoppingToken);
                if (released > 0) logger.LogInformation("Se liberaron {Count} órdenes de tienda que no se recogieron.", released);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "No se pudo correr la liberación de órdenes de tienda.");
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
