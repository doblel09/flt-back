using System.Net;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Pickup;
using Flt.Application.Settings;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

public sealed class TrackingService(IOrderStore orders, ISettingsStore settings, IPickupStore pickupStore, IPaymentProofStore proofs, IClock clock, ILogger<TrackingService> logger) : ITrackingService
{
    public async Task<TrackingDto> GetAsync(string trackingCode, CancellationToken cancellationToken)
    {
        var order = await FindAsync(trackingCode, false, cancellationToken);
        return await ToDtoAsync(order, await orders.FindAppointmentAsync(order.Id, cancellationToken), cancellationToken);
    }

    public async Task<TrackingDto> RespondAsync(string trackingCode, ProposalResponseRequest request, CancellationToken cancellationToken)
    {
        if (request.Accept is null) throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Indica si aceptas la hora propuesta.", new { fields = new[] { "accept" } });
        var order = await FindAsync(trackingCode, true, cancellationToken);
        var appointment = await orders.FindAppointmentForUpdateAsync(order.Id, cancellationToken);
        var now = clock.UtcNow.UtcDateTime;
        if (appointment is null || appointment.Status != AppointmentStatus.Proposed)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.NoProposal, "No hay una hora propuesta para responder.");
        if (appointment.IsProposalExpired(now))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.ProposalExpired, "La hora propuesta ya venció. Escríbenos por WhatsApp para coordinar otra.", new { whatsApp = await WhatsAppAsync(cancellationToken) });

        if (request.Accept.Value)
        {
            appointment.AcceptProposal(now);
            order.Confirm();
            await orders.SaveAsync(cancellationToken);
        }
        else
        {
            appointment.DeclineProposal();
            order.Cancel(clock.UtcNow.UtcDateTime);
            await orders.SaveRestoringStockAsync(order, cancellationToken); // EQU-05
        }

        return await ToDtoAsync(order, appointment, cancellationToken);
    }

    public async Task<TrackingDto> CancelAppointmentAsync(string trackingCode, CancellationToken cancellationToken)
    {
        var order = await FindAsync(trackingCode, true, cancellationToken);
        if (order.IsStore) return await CancelStoreOrderAsync(order, cancellationToken);
        var appointment = await orders.FindAppointmentForUpdateAsync(order.Id, cancellationToken);
        var now = clock.UtcNow.UtcDateTime;
        if (appointment is null || appointment.Status is not (AppointmentStatus.Pending or AppointmentStatus.Approved))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "Esta orden no tiene una cita que se pueda cancelar.");
        if (order.Status is not (OrderStatus.Pending or OrderStatus.Confirmed) || order.HasInitialPayment)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "Esta orden ya no se puede cancelar desde aquí. Escríbenos por WhatsApp.", new { whatsApp = await WhatsAppAsync(cancellationToken) });
        // CIT-09: con menos de 6 horas ya no se cancela aquí; se escribe por WhatsApp.
        if (!appointment.CanBeCancelledByCustomer(now))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.TooLateToCancel,
                "Ya no puedes cancelar desde aquí: faltan menos de 6 horas. Escríbenos por WhatsApp.", new { whatsApp = await WhatsAppAsync(cancellationToken) });

        appointment.Cancel();
        order.Cancel(clock.UtcNow.UtcDateTime);
        await orders.SaveRestoringStockAsync(order, cancellationToken); // EQU-05
        return await ToDtoAsync(order, appointment, cancellationToken);
    }

    /// <summary>025: el cliente cancela su orden de tienda hasta 6 horas antes de la hora de recogida; después, WhatsApp.</summary>
    private async Task<TrackingDto> CancelStoreOrderAsync(Order order, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        if (order.Status != OrderStatus.Pending)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InvalidState, "Esta orden ya no se puede cancelar desde aquí. Escríbenos por WhatsApp.", new { whatsApp = await WhatsAppAsync(cancellationToken) });
        if (!StoreOrderRules.CanBeCancelledByCustomer(order.Status, order.PickupAtUtc, now))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.TooLateToCancel,
                "Ya no puedes cancelar desde aquí: faltan menos de 6 horas para la recogida. Escríbenos por WhatsApp.", new { whatsApp = await WhatsAppAsync(cancellationToken) });

        order.Cancel(now);
        await orders.SaveCancelledStoreOrderAsync(order, cancellationToken); // la existencia vuelve y la hora de recogida queda libre
        return await ToDtoAsync(order, null, cancellationToken);
    }

    private async Task<Order> FindAsync(string trackingCode, bool forUpdate, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(trackingCode) || trackingCode.Length > 64) throw NotFound();
        var order = forUpdate ? await orders.FindOrderByTrackingCodeForUpdateAsync(trackingCode, cancellationToken) : await orders.FindOrderByTrackingCodeAsync(trackingCode, cancellationToken);
        // SEG-07, SEG-08: con los datos borrados, el enlace deja de funcionar.
        return order is { IsDataErased: false } ? order : throw NotFound();
    }

    private async Task<TrackingDto> ToDtoAsync(Order order, Appointment? appointment, CancellationToken cancellationToken)
    {
        var repair = await orders.FindRepairRequestAsync(order.Id, cancellationToken);
        var now = clock.UtcNow.UtcDateTime;
        TrackingAppointmentDto? visit = null;
        var canCancel = false;
        if (appointment is not null)
        {
            var (date, minute) = LocalTime.FromUtc(appointment.StartUtc);
            var (_, endMinute) = LocalTime.FromUtc(appointment.EndUtc);
            var status = appointment.IsProposalExpired(now) ? "Expired" : appointment.Status.ToString();
            var proposed = appointment.Status == AppointmentStatus.Proposed;
            string? requestedDate = null, requestedStart = null;
            if (proposed && appointment.RequestedStartUtc is { } requested)
            {
                var local = LocalTime.FromUtc(requested);
                requestedDate = $"{local.Day:yyyy-MM-dd}";
                requestedStart = Clock(local.Minute);
            }

            visit = new TrackingAppointmentDto($"{date:yyyy-MM-dd}", Clock(minute), Clock(endMinute), status,
                proposed ? DateTime.SpecifyKind(appointment.ProposalExpiresAtUtc!.Value, DateTimeKind.Utc) : null, requestedDate, requestedStart);
            // 022: con el pago inicial recibido, o la compra en camino o instalada, la cancelación (y el reembolso) se coordina por WhatsApp.
            canCancel = appointment.CanBeCancelledByCustomer(now) && order.Status is OrderStatus.Pending or OrderStatus.Confirmed && !order.HasInitialPayment;
        }

        // El WhatsApp solo se ofrece cuando ya no se puede cancelar desde la pantalla.
        TrackingPickupDto? pickup = null;
        TransferAccountsDto? transfer = null;
        if (order.IsStore)
        {
            canCancel = StoreOrderRules.CanBeCancelledByCustomer(order.Status, order.PickupAtUtc, now);
            if (order is { PickupPointId: { } pointId, PickupAtUtc: { } pickupAt })
            {
                var point = await pickupStore.FindPointAsync(pointId, cancellationToken);
                var (day, minute) = LocalTime.FromUtc(pickupAt);
                pickup = new TrackingPickupDto(point?.Name ?? "", point?.Address ?? "", $"{day:yyyy-MM-dd}", Clock(minute), Clock(minute + 60));
            }

            // Mientras la orden espera, quien paga por transferencia necesita ver a dónde.
            if (order is { PaymentMethod: PaymentMethod.Transfer, Status: OrderStatus.Pending })
                transfer = new TransferAccountsDto((await settings.ListBankAccountsAsync(cancellationToken)).Where(a => a.IsActive).Select(a => new TransferAccountDto(a.Bank, a.Holder, a.Number)).ToList());
        }

        // El WhatsApp solo se ofrece cuando ya no se puede cancelar desde la pantalla.
        var whatsApp = (visit is not null || (order.IsStore && order.Status == OrderStatus.Pending)) && !canCancel ? await WhatsAppAsync(cancellationToken) : null;
        // 026: con transferencia, el cliente ve el estado de su comprobante y el motivo si lo rechazaron; nunca el archivo.
        TrackingProofDto? proof = null;
        if (order.PaymentMethod == PaymentMethod.Transfer)
        {
            var latest = await proofs.FindLatestAsync(order.Id, cancellationToken);
            proof = new TrackingProofDto(
                PaymentProofRules.AcceptsUpload(order.PaymentMethod, order.Status, latest?.Status == ProofStatus.Approved), latest?.Status.ToString(),
                latest?.Status == ProofStatus.Rejected ? latest.RejectionReason : null, latest is null ? null : DateTime.SpecifyKind(latest.UploadedAtUtc, DateTimeKind.Utc));
        }

        var lines = order.IsEquipment || order.IsStore
            ? (await orders.ListLinesAsync(order.Id, cancellationToken)).Select(l => new OrderLineDto(l.ProductName, l.Quantity, l.UnitPrice, l.Subtotal)).ToList()
            : [];
        return new TrackingDto(
            RepairRequestRules.FormatNumber(order.Number), order.Status.ToString(), OrderTexts.ServiceOf(order), repair?.BrandName ?? "",
            order.Address, order.City, order.Total, order.PaymentMethod.ToString(), DateTime.SpecifyKind(order.CreatedAtUtc, DateTimeKind.Utc), visit, canCancel, whatsApp,
            order.Type.ToString(), lines, order.DistanceKm, order.DistanceFee, pickup, transfer, proof);
    }

    private async Task<string?> WhatsAppAsync(CancellationToken cancellationToken)
    {
        try
        {
            var value = (await settings.GetBusinessAsync(cancellationToken)).WhatsApp;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "No se pudo leer el WhatsApp del negocio.");
            return null;
        }
    }

    // Un código que no existe y uno mal escrito responden igual: no se confirma ni se descarta nada.
    private static ApiException NotFound() => new(HttpStatusCode.NotFound, ErrorCodes.OrderNotFound, "No encontramos esa orden. Revisa el enlace que te enviamos por correo.");

    private static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";
}
