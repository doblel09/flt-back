using Flt.Application.Drafts;

namespace Flt.Api.Drafts;

/// <summary>
/// BOR-08: marca los borradores vencidos y borra, con sus fotos, los que caducaron hace 5 días o más (<c>Drafts:PurgeAfterDays</c>). Cada
/// <c>Drafts:CleanupIntervalMinutes</c> (15 por omisión) y al arrancar. Las pruebas la apagan con <c>Drafts:CleanupEnabled</c> y llaman a <see cref="IOrderDraftService"/>.
/// </summary>
public sealed class OrderDraftCleanupService(IServiceScopeFactory scopes, DraftOptions options, ILogger<OrderDraftCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.CleanupIntervalMinutes)));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var purged = await scope.ServiceProvider.GetRequiredService<IOrderDraftService>().ExpireAndPurgeAsync(stoppingToken);
                if (purged > 0) logger.LogInformation("Se borraron {Count} borradores del chatbot vencidos.", purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "No se pudo limpiar los borradores del chatbot.");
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
