using System.Net;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Application.Files;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

/// <summary>SEG-07 y SEG-08: anonimiza los datos de las órdenes cerradas. Conserva la orden, sus montos, pagos y facturas; las facturas guardan su propia copia del cliente.</summary>
public sealed class PrivacyService(
    IOrderStore orders, IOutgoingEmailStore emails, IFileStore files, IFileStorage storage, IPaymentProofStore proofs, IAuditService audit, IClock clock, ILogger<PrivacyService> logger) : IPrivacyService
{
    private const string Entity = "Order";

    public async Task<DataErasedDto> EraseCustomerDataAsync(Guid orderId, EraseCustomerDataRequest request, CancellationToken cancellationToken)
    {
        if (request.IdentityConfirmed != true)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Confirma la identidad de la persona antes de borrar sus datos.", new { fields = new[] { "identityConfirmed" } });

        var order = await orders.FindOrderForUpdateAsync(orderId, cancellationToken)
                    ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.OrderNotFound, "No encontramos esa orden.");
        var customerOrders = await orders.ListOrdersByCustomerForUpdateAsync(order.CustomerId, cancellationToken);

        // Todo o nada: si el cliente tiene una orden abierta, no se borra ninguna.
        if (customerOrders.Any(o => o.IsOpen))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.OrderOpen, "No se puede borrar: el cliente tiene una orden abierta.");

        var now = clock.UtcNow.UtcDateTime;
        var erased = 0;
        try
        {
            foreach (var pending in customerOrders.Where(o => !o.IsDataErased))
            {
                await EraseOrderAsync(pending, now, cancellationToken);
                erased++;
            }
        }
        catch (StorageUnavailableException)
        {
            await files.SaveAsync(cancellationToken); // las fotos que ya se borraron del almacén no deben quedar en la base
            throw new ApiException(HttpStatusCode.ServiceUnavailable, ErrorCodes.StorageUnavailable, "No pudimos borrar las fotos en este momento. Inténtalo de nuevo.");
        }

        await AnonymizeCustomerIfDoneAsync(order.CustomerId, customerOrders, cancellationToken);
        await orders.SaveAsync(cancellationToken);
        return new DataErasedDto(erased, DateTime.SpecifyKind(order.DataErasedAtUtc ?? now, DateTimeKind.Utc));
    }

    public async Task<int> EraseExpiredAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var due = (await orders.ListClosedBeforeForUpdateAsync(now - DataErasure.Retention, cancellationToken))
            .Where(o => DataErasure.IsDueForAutomaticErasure(o.Status, o.ClosedAtUtc, o.DataErasedAtUtc, now)).ToList();

        var erased = 0;
        foreach (var order in due)
        {
            try
            {
                await EraseOrderAsync(order, now, cancellationToken);
                var customerOrders = await orders.ListOrdersByCustomerForUpdateAsync(order.CustomerId, cancellationToken);
                await AnonymizeCustomerIfDoneAsync(order.CustomerId, customerOrders, cancellationToken);
                await orders.SaveAsync(cancellationToken);
                erased++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // El almacén no respondió (u otro fallo): esa orden queda para la próxima vuelta y las demás siguen.
                logger.LogError(e, "No se pudieron borrar los datos de la orden {OrderId}.", order.Id);
            }
        }

        return erased;
    }

    /// <summary>Primero el almacén y al final la base: si el almacén falla, la orden no cambia.</summary>
    private async Task EraseOrderAsync(Order order, DateTime now, CancellationToken cancellationToken)
    {
        foreach (var file in await files.ListByOwnerAsync(Entity, order.Id, cancellationToken))
        {
            await storage.DeleteAsync(file.Key, cancellationToken);
            files.Remove(file);
        }

        // 026: el comprobante es un dato del cliente: se borra el archivo y también la fila (el pago que generó se conserva).
        foreach (var proof in await proofs.ListByOrderForUpdateAsync(order.Id, cancellationToken))
        {
            if (await files.FindAsync(proof.FileId, cancellationToken) is { } proofFile)
            {
                await storage.DeleteAsync(proofFile.Key, cancellationToken);
                files.Remove(proofFile);
            }

            proofs.Remove(proof);
        }

        (await orders.FindRepairRequestForUpdateAsync(order.Id, cancellationToken))?.EraseFreeText();
        (await orders.FindAppointmentForUpdateAsync(order.Id, cancellationToken))?.EraseLocation();
        await orders.RemoveNotesAsync(order.Id, cancellationToken);
        foreach (var email in await emails.ListByReferenceForUpdateAsync(EmailReferenceType.Order, order.Id, cancellationToken))
            email.Erase();
        order.EraseData(now);
        // Solo quién y cuándo: lo borrado no se copia al historial.
        audit.Record(Entity, order.Id.ToString(), "DataErased", null, null);
    }

    private async Task AnonymizeCustomerIfDoneAsync(Guid customerId, IReadOnlyList<Order> customerOrders, CancellationToken cancellationToken)
    {
        if (customerOrders.Any(o => !o.IsDataErased)) return;
        (await orders.FindCustomerForUpdateAsync(customerId, cancellationToken))?.Anonymize();
    }
}
