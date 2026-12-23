using Flt.Application.Common;
using Flt.Domain;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Emails;

/// <summary>
/// Una vuelta de envío: toma los correos pendientes cuya hora llegó, los reserva, los genera y los entrega.
/// La entrega es «al menos una vez»: si la API muere justo después de enviar y antes de guardar, el correo
/// se reenvía cuando vence su reserva.
/// </summary>
public sealed class EmailDispatcher(
    IOutgoingEmailStore store,
    IEnumerable<IEmailModelProvider> providers,
    IEmailRenderer renderer,
    IEmailSender sender,
    IClock clock,
    EmailOptions options,
    ILogger<EmailDispatcher> logger)
{
    /// <returns>Cuántos correos se procesaron en esta vuelta (enviados o con fallo).</returns>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var due = await store.ListDueIdsAsync(now, options.Dispatch.BatchSize, cancellationToken);

        var processed = 0;
        foreach (var id in due)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Si otra vuelta lo reservó antes, no es nuestro.
            var email = await store.TryClaimAsync(id, now, options.Dispatch.ClaimLease, cancellationToken);
            if (email is null) continue;

            await DeliverAsync(email, cancellationToken);
            processed++;
        }

        return processed;
    }

    private async Task DeliverAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        var rendered = await TryRenderAsync(email, cancellationToken);
        if (rendered is not null) await TrySendAsync(email, rendered, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Arma el modelo y genera el correo. Un dato faltante no mejora al reintentar: falla de una vez (COR-01).</summary>
    private async Task<RenderedEmail?> TryRenderAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        var provider = providers.FirstOrDefault(p => p.Template == email.Template);
        if (provider is null)
        {
            logger.LogError("No hay proveedor de modelo para la plantilla {Template} (correo {EmailId}).", email.Template, email.Id);
            email.FailPermanently(EmailFailureReason.Unknown, clock.UtcNow);
            return null;
        }

        IEmailModel model;
        try
        {
            model = await provider.BuildAsync(email, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "No se pudo armar el modelo del correo {EmailId} ({Template}).", email.Id, email.Template);
            email.FailPermanently(EmailFailureReason.MissingData, clock.UtcNow);
            return null;
        }

        try
        {
            return await renderer.RenderAsync(model, cancellationToken);
        }
        catch (InvalidEmailModelException exception)
        {
            logger.LogWarning("El correo {EmailId} ({Template}) no se generó: {Message}", email.Id, email.Template, exception.Message);
            email.FailPermanently(EmailFailureReason.MissingData, clock.UtcNow);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Falló la generación del correo {EmailId} ({Template}).", email.Id, email.Template);
            email.FailPermanently(EmailFailureReason.Unknown, clock.UtcNow);
            return null;
        }
    }

    private async Task TrySendAsync(OutgoingEmail email, RenderedEmail rendered, CancellationToken cancellationToken)
    {
        try
        {
            await sender.SendAsync(email.Recipient, rendered, cancellationToken);
            email.MarkSent(clock.UtcNow);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (EmailDeliveryException exception)
        {
            email.RegisterFailure(exception.Reason, clock.UtcNow, options.RetryPolicy);
            LogFailure(email, exception.Reason);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Error inesperado al enviar el correo {EmailId}.", email.Id);
            email.RegisterFailure(EmailFailureReason.Unknown, clock.UtcNow, options.RetryPolicy);
            LogFailure(email, EmailFailureReason.Unknown);
        }
    }

    private void LogFailure(OutgoingEmail email, EmailFailureReason reason)
    {
        if (email.Status == EmailStatus.Failed)
            logger.LogWarning("El correo {EmailId} ({Template}) ya no se volverá a intentar tras {Attempts} intentos: {Reason}.",
                email.Id, email.Template, email.Attempts, reason);
        else
            logger.LogInformation("El correo {EmailId} falló en el intento {Attempts} ({Reason}); se reintenta el {NextAttemptAt:u}.",
                email.Id, email.Attempts, reason, email.NextAttemptAt);
    }
}
