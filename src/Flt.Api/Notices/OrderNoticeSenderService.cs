using Flt.Application.Notices;

namespace Flt.Api.Notices;

/// <summary>
/// AVI-05: cada <c>Notices:PollSeconds</c> (15 por omisión) y al arrancar, envía los avisos de orden completada que ya toca (los nuevos y los que esperan un reintento).
/// Corre aparte de las órdenes: nunca las demora ni las hace fallar. Las pruebas la apagan con <c>Notices:SenderEnabled</c> y llaman a <see cref="IOrderNoticeService"/>.
/// El registro nunca lleva la dirección ni el secreto ni el texto de una excepción (puede traer el servidor).
/// </summary>
public sealed class OrderNoticeSenderService(IServiceScopeFactory scopes, NoticeOptions options, ILogger<OrderNoticeSenderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, options.PollSeconds)));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IOrderNoticeService>().SendDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError("No se pudieron enviar los avisos de orden completada ({ErrorType}).", exception.GetType().Name);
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
