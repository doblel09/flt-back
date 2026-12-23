using System.Net;
using Flt.Application.Agenda;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Files;
using Flt.Application.Passwords;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

public sealed class OrderManagementService(
    IOrderStore orders, IAgendaService agenda, IFileStore files, IFileService fileService, IEmailQueue emails, IUserDirectory users,
    ICurrentUser currentUser, IClock clock, ILogger<OrderManagementService> logger) : IOrderManagementService
{
    public async Task<IReadOnlyList<OrderListItemDto>> ListAsync(string? status, CancellationToken cancellationToken)
    {
        OrderStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed))
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Ese estado no existe.", new { fields = new[] { "status" } });
            filter = parsed;
        }

        return (await orders.ListOrdersAsync(filter, cancellationToken)).Select(r => new OrderListItemDto(
            r.Order.Id, RepairRequestRules.FormatNumber(r.Order.Number), r.Customer.Name, r.Order.Type.ToString(), r.Order.Status.ToString(), r.Order.Total,
            r.Appointment is null ? null : DateTime.SpecifyKind(r.Appointment.StartUtc, DateTimeKind.Utc).ToString("O"), r.Appointment?.Status.ToString())).ToList();
    }

    public async Task<OrderDetailDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        return await DetailAsync(order, cancellationToken);
    }

    public async Task<OrderDetailDto> ApproveAsync(Guid id, CancellationToken cancellationToken)
    {
        var (order, appointment) = await LoadAsync(id, cancellationToken);
        if (appointment.Status != AppointmentStatus.Pending) throw InvalidState("Solo se aprueba una cita pendiente.");
        appointment.Approve();
        order.Confirm();
        await orders.SaveAsync(cancellationToken);
        await NotifyAsync(order, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> RejectAsync(Guid id, RejectAppointmentRequest request, CancellationToken cancellationToken)
    {
        var reason = Appointment.CleanReason(request.Reason);
        if (reason is null)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"Escribe el motivo del rechazo, de hasta {Appointment.MaxReasonLength} letras.", new { fields = new[] { "reason" } });

        var (order, appointment) = await LoadAsync(id, cancellationToken);
        if (appointment.Status != AppointmentStatus.Pending) throw InvalidState("Solo se rechaza una cita pendiente.");
        appointment.Reject(reason);
        order.Cancel(clock.UtcNow.UtcDateTime);
        await orders.SaveRestoringStockAsync(order, cancellationToken); // EQU-05: una orden de equipos devuelve su existencia
        await NotifyAsync(order, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> ProposeAsync(Guid id, ProposeAppointmentRequest request, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        await agenda.ProposeAsync(id, request.Date, request.Start, cancellationToken);
        await NotifyAsync(order, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> AddNoteAsync(Guid id, AddNoteRequest request, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        var text = OrderNote.Clean(request.Text)
            ?? throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"Escribe la nota, de hasta {OrderNote.MaxLength} letras.", new { fields = new[] { "text" } });
        await AddNoteInternalAsync(order.Id, text, cancellationToken);
        await orders.SaveAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> EvaluateAsync(Guid id, EvaluateVisitRequest request, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        if (order.IsEquipment) throw InvalidState("Una compra de equipos no se evalúa: el pago inicial y el saldo se manejan aparte.");
        if (order.Status != OrderStatus.Confirmed) throw InvalidState("Solo se evalúa una orden con la cita aprobada.");
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : OrderNote.Clean(request.Note)
            ?? throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"La nota puede tener hasta {OrderNote.MaxLength} letras.", new { fields = new[] { "note" } });
        order.Evaluate();
        if (note is not null) await AddNoteInternalAsync(order.Id, note, cancellationToken);
        await orders.SaveAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> RegisterPaymentAsync(Guid id, RegisterPaymentRequest request, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        // Verificar un comprobante de transferencia llega con el requerimiento 026: aquí solo se registra el efectivo recibido.
        if (!string.Equals(request.Method ?? nameof(PaymentMethod.Cash), nameof(PaymentMethod.Cash), StringComparison.OrdinalIgnoreCase))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Por ahora solo se registra el pago en efectivo.", new { fields = new[] { "method" } });
        if (request.Amount is not > 0 || request.Amount > 99_999_999m || decimal.Round(request.Amount.Value, 2) != request.Amount)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Escribe el monto recibido, mayor que cero.", new { fields = new[] { "amount" } });
        if (order.Status is not (OrderStatus.Confirmed or OrderStatus.Evaluated)) throw InvalidState("El pago se registra cuando la visita ya está confirmada.");

        orders.AddPayment(Payment.Create(order.Id, request.Amount.Value, PaymentMethod.Cash, currentUser.UserId, clock.UtcNow.UtcDateTime));
        await orders.SaveAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> CloseAsync(Guid id, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        if (order.IsEquipment) throw InvalidState("Una compra de equipos no se cierra desde aquí: el pago inicial y el saldo se manejan aparte.");
        if (order.Status != OrderStatus.Evaluated) throw InvalidState("Solo se cierra una orden evaluada.");
        // REP-05: sin el cobro registrado, la orden sigue Evaluada.
        if ((await orders.ListPaymentsAsync(id, cancellationToken)).Count == 0)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.PaymentRequired, "Registra el pago antes de cerrar la orden.");
        order.Close(paymentRegistered: true, clock.UtcNow.UtcDateTime);
        await orders.SaveAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    private async Task<(Order Order, Appointment Appointment)> LoadAsync(Guid id, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        var appointment = await orders.FindAppointmentForUpdateAsync(id, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.NoAppointment, "Esta orden no tiene una cita: coordina la visita con el cliente.");
        return (order, appointment);
    }

    private async Task AddNoteInternalAsync(Guid orderId, string text, CancellationToken cancellationToken)
    {
        var author = currentUser.UserId is { } userId ? await users.FindAsync(userId, cancellationToken) : null;
        orders.AddNote(OrderNote.Create(orderId, text, author?.Id, author?.Name ?? "Equipo", clock.UtcNow.UtcDateTime));
    }

    private async Task NotifyAsync(Order order, CancellationToken cancellationToken)
    {
        // La decisión ya se guardó: si el correo no entra a la cola, se registra y no se deshace nada.
        try
        {
            var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken);
            if (customer is not null) await emails.EnqueueAsync(EmailTemplate.AppointmentUpdated, customer.Email, EmailReferenceType.Order, order.Id, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "No se pudo poner en la cola el correo de la cita de la orden {OrderId}.", order.Id);
        }
    }

    private async Task<OrderDetailDto> DetailAsync(Order order, CancellationToken cancellationToken)
    {
        var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken) ?? throw NotFound();
        var repair = await orders.FindRepairRequestAsync(order.Id, cancellationToken);
        var appointment = await orders.FindAppointmentAsync(order.Id, cancellationToken);
        var photos = new List<string>();
        foreach (var file in await files.ListByOwnerAsync("Order", order.Id, cancellationToken))
        {
            try
            {
                photos.Add(await fileService.GetReadUrlAsync(file.Id, new FileViewer(true), cancellationToken));
            }
            catch (ApiException e)
            {
                logger.LogWarning(e, "No se pudo armar la URL de la foto {FileId}.", file.Id);
            }
        }

        var notes = (await orders.ListNotesAsync(order.Id, cancellationToken)).Select(n => new NoteDto(n.Id, n.Text, n.AuthorName, DateTime.SpecifyKind(n.CreatedAtUtc, DateTimeKind.Utc))).ToList();
        var payments = (await orders.ListPaymentsAsync(order.Id, cancellationToken)).Select(p => new PaymentDto(p.Id, p.Amount, p.Method.ToString(), DateTime.SpecifyKind(p.CreatedAtUtc, DateTimeKind.Utc))).ToList();

        var lines = (await orders.ListLinesAsync(order.Id, cancellationToken)).Select(l => new OrderLineDto(l.ProductName, l.Quantity, l.UnitPrice, l.Subtotal)).ToList();

        return new OrderDetailDto(
            order.Id, RepairRequestRules.FormatNumber(order.Number), order.Status.ToString(), OrderTexts.ServiceOf(order), repair?.BrandName ?? "", repair?.Model,
            repair?.SymptomList.Select(s => s.ToString()).ToList() ?? [], repair?.Description, repair?.PropertyType.ToString() ?? "",
            new PanelCustomerDto(customer.Name, customer.Phone, customer.Email), order.Address, order.City, order.Reference, order.Latitude, order.Longitude,
            order.DistanceKm, order.BaseFee, order.DistanceFee, order.Total, order.PaymentMethod.ToString(),
            appointment is null ? null : ToPanel(appointment), photos, notes, payments, DateTime.SpecifyKind(order.CreatedAtUtc, DateTimeKind.Utc),
            order.DataErasedAtUtc is { } erased ? DateTime.SpecifyKind(erased, DateTimeKind.Utc) : null,
            order.Type.ToString(), lines);
    }

    private static PanelAppointmentDto ToPanel(Appointment a)
    {
        var (date, minute) = LocalTime.FromUtc(a.StartUtc);
        var (_, endMinute) = LocalTime.FromUtc(a.EndUtc);
        string? requestedDate = null, requestedStart = null;
        if (a.RequestedStartUtc is { } requested)
        {
            var local = LocalTime.FromUtc(requested);
            requestedDate = $"{local.Day:yyyy-MM-dd}";
            requestedStart = $"{local.Minute / 60:00}:{local.Minute % 60:00}";
        }

        return new PanelAppointmentDto(a.Id, $"{date:yyyy-MM-dd}", $"{minute / 60:00}:{minute % 60:00}", $"{endMinute / 60:00}:{endMinute % 60:00}", a.Status.ToString(),
            a.RejectionReason, a.ProposalExpiresAtUtc is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : null, requestedDate, requestedStart);
    }

    private static ApiException NotFound() => new(HttpStatusCode.NotFound, ErrorCodes.OrderNotFound, "No encontramos esa orden.");

    private static ApiException InvalidState(string message) => new(HttpStatusCode.Conflict, ErrorCodes.InvalidState, message);
}
