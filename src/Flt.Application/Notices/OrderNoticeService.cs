using System.Net;
using Flt.Application.Common;
using Flt.Domain.Notices;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Notices;

public sealed class OrderNoticeService(
    IOrderNoticeStore notices, IWebhookSender sender, IClock clock, NoticeOptions options, ILogger<OrderNoticeService> logger) : IOrderNoticeService
{
    public async Task<OrderNoticeDto> GetStatusAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var notice = await notices.FindByOrderAsync(orderId, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.NoticeNotFound, "Esta orden no tiene aviso al chatbot.");

        // Sin dirección configurada, lo que está pendiente no puede salir: se muestra «No configurado». Lo ya enviado o fallido sigue siendo verdad.
        var status = notice.Status == NoticeStatus.Pending && !options.IsConfigured ? "NotConfigured" : notice.Status.ToString();
        return new OrderNoticeDto(status, notice.Attempts, AsUtc(notice.LastAttemptAtUtc), AsUtc(notice.SentAtUtc));
    }

    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        // AVI-07: sin dirección no se envía nada ni se cuentan intentos; los avisos esperan.
        if (!options.IsConfigured) return 0;

        var attempted = 0;
        foreach (var notice in await notices.ListDueForUpdateAsync(clock.UtcNow.UtcDateTime, options.BatchSize, cancellationToken))
        {
            // Dos instancias de la API (o dos rondas) no envían el mismo aviso a la vez: quien lo reclama primero lo envía. El plazo cubre el tiempo de espera del envío.
            var lease = clock.UtcNow.UtcDateTime.AddSeconds(options.RequestTimeoutSeconds + 60);
            if (!await notices.TryClaimAsync(notice.Id, notice.NextAttemptAtUtc, lease, cancellationToken)) continue;

            // Cada intento se firma con la hora de ese momento; el cuerpo y el id son siempre los mismos (AVI-06).
            var timestamp = clock.UtcNow.ToUnixTimeSeconds();
            var message = new WebhookMessage(notice.Id, notice.PayloadJson, timestamp, NoticeSignature.Compute(options.SigningSecret!, timestamp, notice.PayloadJson));

            WebhookResult result;
            try
            {
                result = await sender.SendAsync(message, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // El texto de la excepción puede traer el servidor: solo se registra su tipo.
                logger.LogWarning("El envío del aviso {NoticeId} falló ({ErrorType}).", notice.Id, exception.GetType().Name);
                result = new WebhookResult(false, "Error al enviar");
            }

            var now = clock.UtcNow.UtcDateTime;
            if (result.Success)
            {
                notice.MarkSent(now);
            }
            else if (notice.RegisterFailure(now, string.IsNullOrWhiteSpace(result.Error) ? "Sin respuesta" : result.Error, options.MaxRetry) == NoticeStatus.Failed)
            {
                logger.LogError("El aviso {NoticeId} de la orden {OrderId} no se pudo enviar y quedó como fallido tras {Attempts} intentos ({LastError}).", notice.Id, notice.OrderId, notice.Attempts, notice.LastError);
            }

            await notices.SaveAsync(cancellationToken);
            attempted++;
        }

        return attempted;
    }

    private static DateTime? AsUtc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;
}
