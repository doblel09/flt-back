using System.Net;
using Flt.Application.Agenda;
using Flt.Application.Audit;
using Flt.Application.Catalog;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Files;
using Flt.Application.Invoices;
using Flt.Application.Passwords;
using Flt.Application.Pickup;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

public sealed class OrderManagementService(
    IOrderStore orders, IAgendaService agenda, IFileStore files, IFileService fileService, IEmailQueue emails, IUserDirectory users,
    IInvoiceService invoices, IInvoiceStore invoiceStore, IAuditService audit, ICurrentUser currentUser, IClock clock, IPickupService pickup, IPickupStore pickupStore,
    IPaymentProofStore proofs, ILogger<OrderManagementService> logger) : IOrderManagementService
{
    public async Task<IReadOnlyList<OrderListItemDto>> ListAsync(string? status, ProductAccess access, CancellationToken cancellationToken)
    {
        OrderStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed))
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Ese estado no existe.", new { fields = new[] { "status" } });
            filter = parsed;
        }

        // 025: cada rol ve las órdenes de los tipos de su área (el técnico, reparaciones y equipos; el vendedor, tienda; el administrador, todas).
        var types = OrderAreas.TypesFor(access.Intercom, access.Electronics);
        if (types.Count == 0) throw Forbidden();
        var rows = await orders.ListOrdersAsync(filter, types, cancellationToken);
        var points = (await pickupStore.ListPointsAsync(activeOnly: false, cancellationToken)).ToDictionary(p => p.Id, p => p.Name);
        return rows.Select(r => new OrderListItemDto(
            r.Order.Id, RepairRequestRules.FormatNumber(r.Order.Number), r.Customer.Name, r.Order.Type.ToString(), r.Order.Status.ToString(), r.Order.Total,
            r.Appointment is null ? null : DateTime.SpecifyKind(r.Appointment.StartUtc, DateTimeKind.Utc).ToString("O"), r.Appointment?.Status.ToString(),
            r.Order.PickupAtUtc is { } pickupAt ? DateTime.SpecifyKind(pickupAt, DateTimeKind.Utc).ToString("O") : null,
            r.Order.PickupPointId is { } pointId && points.TryGetValue(pointId, out var pointName) ? pointName : null,
            r.Order.Channel.ToString())).ToList();
    }

    public async Task<OrderDetailDto> GetAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        return await DetailAsync(order, cancellationToken);
    }

    private async Task<OrderDetailDto> DetailOfAsync(Guid id, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        return await DetailAsync(order, cancellationToken);
    }

    public async Task<OrderDetailDto> ApproveAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var (order, appointment) = await LoadAsync(id, access, cancellationToken);
        if (appointment.Status != AppointmentStatus.Pending) throw InvalidState("Solo se aprueba una cita pendiente.");
        appointment.Approve();
        order.Confirm();
        await orders.SaveAsync(cancellationToken);
        await NotifyAsync(order, cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> RejectAsync(Guid id, RejectAppointmentRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var reason = Appointment.CleanReason(request.Reason);
        if (reason is null)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"Escribe el motivo del rechazo, de hasta {Appointment.MaxReasonLength} letras.", new { fields = new[] { "reason" } });

        var (order, appointment) = await LoadAsync(id, access, cancellationToken);
        if (appointment.Status != AppointmentStatus.Pending) throw InvalidState("Solo se rechaza una cita pendiente.");
        appointment.Reject(reason);
        order.Cancel(clock.UtcNow.UtcDateTime);
        await orders.SaveRestoringStockAsync(order, cancellationToken); // EQU-05: una orden de equipos devuelve su existencia
        await NotifyAsync(order, cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> ProposeAsync(Guid id, ProposeAppointmentRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (order.IsStore) throw InvalidState(StoreHasNoAppointment);
        if (order.Status is not (OrderStatus.Pending or OrderStatus.Confirmed)) throw InvalidState("Ya no se puede proponer otra hora a esta orden.");
        await agenda.ProposeAsync(id, request.Date, request.Start, cancellationToken);
        await NotifyAsync(order, cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> AddNoteAsync(Guid id, AddNoteRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        var text = OrderNote.Clean(request.Text)
            ?? throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"Escribe la nota, de hasta {OrderNote.MaxLength} letras.", new { fields = new[] { "text" } });
        await AddNoteInternalAsync(order.Id, text, cancellationToken);
        await orders.SaveAsync(cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> EvaluateAsync(Guid id, EvaluateVisitRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (order.IsStore) throw InvalidState("Una orden de tienda no se evalúa: se entrega al recogerla.");
        if (order.IsEquipment) throw InvalidState("Una compra de equipos no se evalúa: el pago inicial y el saldo se manejan aparte.");
        if (order.Status != OrderStatus.Confirmed) throw InvalidState("Solo se evalúa una orden con la cita aprobada.");
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : OrderNote.Clean(request.Note)
            ?? throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"La nota puede tener hasta {OrderNote.MaxLength} letras.", new { fields = new[] { "note" } });
        order.Evaluate();
        if (note is not null) await AddNoteInternalAsync(order.Id, note, cancellationToken);
        await orders.SaveAsync(cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> RegisterPaymentAsync(Guid id, RegisterPaymentRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (order.IsStore) throw InvalidState("El pago de una orden de tienda se registra al entregarla.");
        if (order.IsEquipment) return await RegisterEquipmentPaymentAsync(order, request, cancellationToken);
        // Verificar un comprobante de transferencia llega con el requerimiento 026: aquí solo se registra el efectivo recibido.
        if (!string.Equals(request.Method ?? nameof(PaymentMethod.Cash), nameof(PaymentMethod.Cash), StringComparison.OrdinalIgnoreCase))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Por ahora solo se registra el pago en efectivo.", new { fields = new[] { "method" } });
        if (request.Amount is not > 0 || request.Amount > 99_999_999m || decimal.Round(request.Amount.Value, 2) != request.Amount)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Escribe el monto recibido, mayor que cero.", new { fields = new[] { "amount" } });
        if (order.Status is not (OrderStatus.Confirmed or OrderStatus.Evaluated)) throw InvalidState("El pago se registra cuando la visita ya está confirmada.");

        orders.AddPayment(Payment.Create(order.Id, request.Amount.Value, PaymentMethod.Cash, currentUser.UserId, clock.UtcNow.UtcDateTime));
        await orders.SaveAsync(cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    // ---- 022: pago inicial, En camino, Instalada y el resto de una compra de equipos ----

    public async Task<OrderDetailDto> RegisterInitialPaymentAsync(Guid id, RegisterInitialPaymentRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (!order.IsEquipment) throw InvalidState("Solo una compra de equipos lleva pago inicial.");
        if (order.HasInitialPayment) throw InvalidState("Esta orden ya tiene su pago inicial.");
        if (order.Status != OrderStatus.Confirmed || order.Total is not { } total) throw InvalidState("El pago inicial se recibe cuando la orden está aprobada.");

        var (method, invalid) = ParsePayment(request, EquipmentPaymentRules.IsValidInitialAmount(request.Amount ?? 0m, total) && request.Amount <= InvoiceMath.MaxAmount);
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidPayment,
                $"Revisa el pago inicial: el monto debe ser mayor que cero y no pasar del total ({InvoiceTexts.Money(total)}), y el método, efectivo o transferencia.", new { fields = invalid });

        var amount = request.Amount!.Value;
        var lines = await orders.ListLinesAsync(order.Id, cancellationToken);
        // Todo o nada: si la factura no se puede emitir, lanza antes de tocar la orden y no se guarda ni el pago.
        var invoice = await invoices.IssueForEquipmentOrderAsync(order, lines, amount, method, cancellationToken);
        order.RegisterInitialPayment(amount, invoice.Id);
        await SaveInvoiceSideAsync("El pago inicial ya se registró.", cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> ChangeStatusAsync(Guid id, ChangeOrderStatusRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var asked = request.Status?.Trim();
        var enRoute = string.Equals(asked, nameof(OrderStatus.EnRoute), StringComparison.OrdinalIgnoreCase);
        if (!enRoute && !string.Equals(asked, nameof(OrderStatus.Installed), StringComparison.OrdinalIgnoreCase))
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "El estado debe ser En camino o Instalada.", new { fields = new[] { "status" } });

        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (!order.IsEquipment) throw InvalidState("Solo una compra de equipos pasa por En camino e Instalada.");
        if (enRoute)
        {
            if (order.Status != OrderStatus.Confirmed) throw InvalidState("Solo se pone en camino una compra aprobada.");
            // EQU-06: sin el pago inicial, la orden no pasa a En camino.
            if (!order.HasInitialPayment) throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InitialPaymentRequired, "Registra el pago inicial antes de marcar la orden en camino.");
            order.MarkEnRoute();
        }
        else
        {
            if (order.Status != OrderStatus.EnRoute) throw InvalidState("Solo se marca instalada una compra que va en camino.");
            order.MarkInstalled();
        }

        await orders.SaveAsync(cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    /// <summary>EQU-07: el resto contra entrega va a la orden y a su factura, sin pasar del saldo.</summary>
    private async Task<OrderDetailDto> RegisterEquipmentPaymentAsync(Order order, RegisterPaymentRequest request, CancellationToken cancellationToken)
    {
        if (order.Status is not (OrderStatus.Confirmed or OrderStatus.EnRoute or OrderStatus.Installed))
            throw InvalidState("El resto se cobra con la compra aprobada, en camino o instalada.");
        if (order.InvoiceId is not { } invoiceId || !order.HasInitialPayment)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.InitialPaymentRequired, "Registra el pago inicial antes de cobrar el resto.");
        var invoice = await invoiceStore.FindForUpdateAsync(invoiceId, cancellationToken) ?? throw InvalidState("No encontramos la factura de esta compra.");
        if (invoice.Status == InvoiceStatus.Voided) throw InvalidState("La factura de esta compra está anulada: revísala antes de cobrar.");

        var (method, invalid) = ParsePayment(new RegisterInitialPaymentRequest(request.Amount, request.Method), EquipmentPaymentRules.IsValidBalancePayment(request.Amount ?? 0m, invoice.Balance));
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidPayment,
                $"Revisa el pago: el monto debe ser mayor que cero y no pasar del saldo ({InvoiceTexts.Money(invoice.Balance)}), y el método, efectivo o transferencia.", new { fields = invalid });

        var amount = request.Amount!.Value;
        invoice.ApplyPayment(amount);
        invoiceStore.AddPayment(Payment.CreateForOrderAndInvoice(order.Id, invoice.Id, amount, method, currentUser.UserId, clock.UtcNow.UtcDateTime));
        audit.Record("Invoice", invoice.Id.ToString(), "PaymentRegistered", null, amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        await SaveInvoiceSideAsync("El saldo cambió mientras registrabas el pago. Revisa el saldo e inténtalo de nuevo.", cancellationToken);
        return await DetailOfAsync(order.Id, cancellationToken);
    }

    /// <summary>EQU-07: una compra de equipos se cierra instalada y con la factura saldada.</summary>
    private async Task<OrderDetailDto> CloseEquipmentAsync(Order order, CancellationToken cancellationToken)
    {
        if (!order.IsOpen) throw InvalidState("Esta orden ya no está abierta.");
        var balance = order.Total ?? 0m;
        if (order.InvoiceId is { } invoiceId)
        {
            var invoice = await invoiceStore.FindAsync(invoiceId, cancellationToken) ?? throw InvalidState("No encontramos la factura de esta compra.");
            if (invoice.Status == InvoiceStatus.Voided) throw InvalidState("La factura de esta compra está anulada: revísala antes de cerrar.");
            balance = invoice.Balance;
        }

        // Con pago inicial y saldo, el aviso es el saldo sin importar el paso en que va la orden.
        if (order.HasInitialPayment && balance > 0)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.BalancePending, $"Todavía hay un saldo de {InvoiceTexts.Money(balance)}: cóbralo antes de cerrar la orden.", new { balance });
        if (order.Status != OrderStatus.Installed) throw InvalidState("Solo se cierra una compra instalada.");

        order.CloseEquipment(balance, clock.UtcNow.UtcDateTime);
        await orders.SaveAsync(cancellationToken);
        return await DetailOfAsync(order.Id, cancellationToken);
    }

    /// <summary>Lee el método (efectivo o transferencia; vacío = efectivo) y marca los campos inválidos.</summary>
    private static (PaymentMethod Method, List<string> Invalid) ParsePayment(RegisterInitialPaymentRequest request, bool amountIsValid)
    {
        var method = PaymentMethod.Cash;
        var invalid = new List<string>();
        if (!amountIsValid || request.Amount is null) invalid.Add("amount");
        if (!string.IsNullOrWhiteSpace(request.Method) && !(Enum.TryParse(request.Method.Trim(), true, out method) && Enum.IsDefined(method))) invalid.Add("method");
        return (method, invalid);
    }

    private async Task SaveInvoiceSideAsync(string conflictMessage, CancellationToken cancellationToken)
    {
        try
        {
            await invoiceStore.SaveAsync(cancellationToken);
        }
        catch (InvoiceConflictException)
        {
            throw InvalidState(conflictMessage);
        }
    }

    public async Task<OrderDetailDto> CloseAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (order.IsStore) throw InvalidState("Una orden de tienda se cierra al entregarla.");
        if (order.IsEquipment) return await CloseEquipmentAsync(order, cancellationToken);
        if (order.Status != OrderStatus.Evaluated) throw InvalidState("Solo se cierra una orden evaluada.");
        // REP-05: sin el cobro registrado, la orden sigue Evaluada.
        if ((await orders.ListPaymentsAsync(id, cancellationToken)).Count == 0)
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.PaymentRequired, "Registra el pago antes de cerrar la orden.");
        order.Close(paymentRegistered: true, clock.UtcNow.UtcDateTime);
        await orders.SaveAsync(cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    // ---- 025: orden de tienda ----

    public async Task<OrderDetailDto> CancelAsync(Guid id, CancelOrderRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is { Length: > Appointment.MaxReasonLength })
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, $"El motivo puede tener hasta {Appointment.MaxReasonLength} letras.", new { fields = new[] { "reason" } });

        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (!order.IsStore) throw InvalidState("Solo se cancela desde aquí una orden de tienda. Las citas se rechazan desde la cita.");
        if (order.Status != OrderStatus.Pending) throw InvalidState("Solo se cancela una orden de tienda pendiente.");

        order.Cancel(clock.UtcNow.UtcDateTime);
        audit.Record("Order", order.Id.ToString(), "Cancelled", OrderStatus.Pending.ToString(), reason ?? OrderStatus.Cancelled.ToString());
        // La existencia vuelve, la hora de recogida queda libre y la línea del historial se guarda en la misma transacción.
        await orders.SaveCancelledStoreOrderAsync(order, cancellationToken);
        return await DetailOfAsync(id, cancellationToken);
    }

    public async Task<OrderDetailDto> ChangePickupAsync(Guid id, ChangePickupRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (!order.IsStore) throw InvalidState("Solo se cambia la hora de recogida de una orden de tienda.");
        if (order.Status != OrderStatus.Pending) throw InvalidState("Solo se cambia la recogida de una orden de tienda pendiente.");
        // TIE-07: la hora se cambia antes del plazo; pasadas las 48 horas la orden ya es de la tarea, aunque aún no haya corrido.
        if (StoreOrderRules.IsDueForRelease(order.Type, order.Status, order.PickupAtUtc, clock.UtcNow.UtcDateTime))
            throw InvalidState("Ya pasó el plazo de 48 horas de esta orden: se libera sola y no se puede cambiar la hora.");
        if (request.PickupPointId is not { } pointId)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Elige el punto y la hora de recogida.", new { fields = new[] { "pickupPointId" } });

        // Todo o nada: la hora vieja se libera y la nueva se toma en el mismo turno del punto, con su cupo.
        await using (var scope = await pickup.BeginReservationAsync(pointId, cancellationToken))
        {
            await pickup.ReleaseOrderBookingsAsync(order.Id, cancellationToken);
            var reservation = await pickup.ReserveAsync(pointId, request.Date, request.Start, order.Id, cancellationToken);
            var before = order.PickupAtUtc;
            order.ChangePickup(reservation.Point.Id, reservation.StartUtc);
            audit.Record("Order", order.Id.ToString(), "PickupChanged", before is { } old ? old.ToString("O") : null, reservation.StartUtc.ToString("O"));
            await orders.SaveAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        return await DetailOfAsync(id, cancellationToken);
    }

    // ---- 026: entrega de una orden de tienda ----

    public async Task<OrderDetailDto> DeliverAsync(Guid id, DeliverOrderRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (!order.IsStore) throw InvalidState("Solo se entrega una orden de tienda.");
        if (order.Status != OrderStatus.Pending) throw InvalidState("Solo se entrega una orden de tienda pendiente.");
        var now = clock.UtcNow.UtcDateTime;
        // TIE-07: pasadas las 48 horas la orden ya es de la tarea de liberación, aunque aún no haya corrido.
        if (StoreOrderRules.IsDueForRelease(order.Type, order.Status, order.PickupAtUtc, now))
            throw InvalidState("Ya pasó el plazo de 48 horas de esta orden: se libera sola y ya no se puede entregar.");

        var total = order.Total ?? 0m;
        var paid = (await orders.ListPaymentsAsync(order.Id, cancellationToken)).Sum(p => p.Amount);
        var hasApprovedProof = await proofs.HasApprovedAsync(order.Id, cancellationToken);

        // TIE-04: en efectivo, quien entrega confirma que recibió el total y el pago se registra en el mismo paso. Una transferencia no se sustituye con efectivo.
        if (order.PaymentMethod == PaymentMethod.Cash && request.CashReceived == true && paid < total)
        {
            orders.AddPayment(Payment.Create(order.Id, total - paid, PaymentMethod.Cash, currentUser.UserId, now));
            paid = total;
        }

        if (!PaymentProofRules.IsStorePaid(order.PaymentMethod, paid, total, hasApprovedProof))
            throw new ApiException(HttpStatusCode.Conflict, ErrorCodes.PaymentRequired,
                order.PaymentMethod == PaymentMethod.Cash
                    ? "Confirma que recibiste el pago en efectivo antes de entregar la orden."
                    : "El comprobante de la transferencia debe estar aprobado antes de entregar la orden.");

        order.Deliver(paymentConfirmed: true, now);
        audit.Record("Order", order.Id.ToString(), "Delivered", OrderStatus.Pending.ToString(), OrderStatus.Closed.ToString());
        // Todo o nada y una sola vez: si otra petición entregó o canceló la orden en ese instante, esta no guarda ni su pago.
        if (!await orders.SaveDeliveredStoreOrderAsync(order, cancellationToken))
            throw InvalidState("Esta orden ya cambió: revísala antes de entregarla.");
        return await DetailOfAsync(id, cancellationToken);
    }

    private async Task<(Order Order, Appointment Appointment)> LoadAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var order = await orders.FindOrderForUpdateAsync(id, cancellationToken) ?? throw NotFound();
        Require(access, order);
        if (order.IsStore) throw InvalidState(StoreHasNoAppointment);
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
            if (customer is { HasEmail: true }) await emails.EnqueueAsync(EmailTemplate.AppointmentUpdated, customer.Email, EmailReferenceType.Order, order.Id, cancellationToken);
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
        var paymentRows = await orders.ListPaymentsAsync(order.Id, cancellationToken);
        EquipmentPaymentDto? summary = null;
        if (order.IsEquipment)
        {
            // 022: el saldo sale de la factura (donde también caen los pagos hechos desde Facturas); sin pago inicial, todo el total.
            var total = order.Total ?? 0m;
            var invoice = order.InvoiceId is { } invoiceId ? await invoiceStore.FindAsync(invoiceId, cancellationToken) : null;
            if (invoice is null)
                summary = new EquipmentPaymentDto(total, 0m, total, order.InitialPaymentAmount, null, null, null);
            else
            {
                summary = new EquipmentPaymentDto(total, invoice.PaidAmount, invoice.Balance, order.InitialPaymentAmount, invoice.Id, invoice.Number is { } number ? InvoiceMath.FormatNumber(number) : null, invoice.Status.ToString());
                paymentRows = await invoiceStore.ListPaymentsAsync(invoice.Id, cancellationToken);
            }
        }

        var payments = paymentRows.Select(p => new PaymentDto(p.Id, p.Amount, p.Method.ToString(), DateTime.SpecifyKind(p.CreatedAtUtc, DateTimeKind.Utc))).ToList();

        var lines = (await orders.ListLinesAsync(order.Id, cancellationToken)).Select(l => new OrderLineDto(l.ProductName, l.Quantity, l.UnitPrice, l.Subtotal)).ToList();
        var pickupInfo = await PickupOfAsync(order, cancellationToken);
        var proof = await ProofOfAsync(order, cancellationToken);

        return new OrderDetailDto(
            order.Id, RepairRequestRules.FormatNumber(order.Number), order.Status.ToString(), OrderTexts.ServiceOf(order), repair?.BrandName ?? "", repair?.Model,
            repair?.SymptomList.Select(s => s.ToString()).ToList() ?? [], repair?.Description, repair?.PropertyType.ToString() ?? "",
            new PanelCustomerDto(customer.Name, customer.Phone, customer.HasEmail ? customer.Email : null), order.Address, order.City, order.Reference, order.Latitude, order.Longitude,
            order.DistanceKm, order.BaseFee, order.DistanceFee, order.Total, order.PaymentMethod.ToString(),
            appointment is null ? null : ToPanel(appointment), photos, notes, payments, DateTime.SpecifyKind(order.CreatedAtUtc, DateTimeKind.Utc),
            order.DataErasedAtUtc is { } erased ? DateTime.SpecifyKind(erased, DateTimeKind.Utc) : null,
            order.Type.ToString(), lines, summary, pickupInfo, proof, order.Channel.ToString(), repair?.ApartmentCount);
    }

    /// <summary>026: el comprobante más reciente, sin la URL del archivo (esa se pide aparte y vence).</summary>
    private async Task<PanelProofDto?> ProofOfAsync(Order order, CancellationToken cancellationToken)
    {
        var proof = await proofs.FindLatestAsync(order.Id, cancellationToken);
        if (proof is null) return null;
        var file = await files.FindAsync(proof.FileId, cancellationToken);
        var verifier = proof.VerifiedById is { } verifierId ? await users.FindAsync(verifierId, cancellationToken) : null;
        return new PanelProofDto(
            proof.Id, proof.Status.ToString(), proof.RejectionReason, DateTime.SpecifyKind(proof.UploadedAtUtc, DateTimeKind.Utc),
            proof.VerifiedAtUtc is { } verified ? DateTime.SpecifyKind(verified, DateTimeKind.Utc) : null, verifier?.Name, file?.FileName ?? "", file?.ContentType ?? "", file?.Size ?? 0);
    }

    private async Task<PanelPickupDto?> PickupOfAsync(Order order, CancellationToken cancellationToken)
    {
        if (order is not { IsStore: true, PickupPointId: { } pointId, PickupAtUtc: { } pickupAt }) return null;
        var point = await pickupStore.FindPointAsync(pointId, cancellationToken);
        var (day, minute) = LocalTime.FromUtc(pickupAt);
        return new PanelPickupDto(pointId, point?.Name ?? "", point?.Address ?? "", $"{day:yyyy-MM-dd}", $"{minute / 60:00}:{minute % 60:00}", $"{(minute + 60) / 60:00}:{(minute + 60) % 60:00}",
            DateTime.SpecifyKind(order.ReleaseAtUtc!.Value, DateTimeKind.Utc));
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

    /// <summary>025, decisión 7: cada tipo de orden es de un área; quien no la tiene recibe 403 aunque la orden exista.</summary>
    private static void Require(ProductAccess access, Order order)
    {
        if (!access.Can(OrderAreas.AreaOf(order.Type))) throw Forbidden();
    }

    private static ApiException Forbidden() => new(HttpStatusCode.Forbidden, ErrorCodes.AccessDenied, "No tienes permiso para las órdenes de ese tipo.");

    private const string StoreHasNoAppointment = "Una orden de tienda no tiene cita: se recoge en el punto elegido. Cambia la hora de recogida o cancela la orden.";

    private static ApiException NotFound() => new(HttpStatusCode.NotFound, ErrorCodes.OrderNotFound, "No encontramos esa orden.");

    private static ApiException InvalidState(string message) => new(HttpStatusCode.Conflict, ErrorCodes.InvalidState, message);
}
