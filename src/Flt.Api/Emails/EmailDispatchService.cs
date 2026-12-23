using Flt.Application.Emails;

namespace Flt.Api.Emails;

/// <summary>Envía los correos pendientes en segundo plano: una vuelta al arrancar y otra cada Emails:Dispatch:IntervalSeconds.</summary>
public sealed class EmailDispatchService(IServiceScopeFactory scopes, EmailOptions options, ILogger<EmailDispatchService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Dispatch.Interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Una vuelta fallida no tumba la API: se reintenta en la siguiente.
                logger.LogError(exception, "Falló una vuelta del envío de correos.");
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
