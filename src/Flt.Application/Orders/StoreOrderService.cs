using System.Net;
using System.Security.Cryptography;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Passwords;
using Flt.Application.Pickup;
using Flt.Application.Settings;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

public sealed class StoreOrderService(
    IOrderStore orders, IStoreCart cart, IPickupService pickup, ISettingsStore settings, IEmailQueue emails, IUserDirectory users, IClock clock,
    ILogger<StoreOrderService> logger) : IStoreOrderService
{
    public async Task<StoreOrderCreatedDto> CreateAsync(CreateStoreOrderRequest request, OrderChannel channel, CancellationToken cancellationToken)
    {
        var payment = Enum.TryParse<PaymentMethod>(request.PaymentMethod, true, out var parsedPayment) && Enum.IsDefined(parsedPayment) ? parsedPayment : (PaymentMethod?)null;
        var invalid = StoreOrderRules.InvalidFields(new StoreOrderInput(request.Name, request.Phone, request.Email, payment, request.AcceptedTerms)).ToList();
        if (request.PickupPointId is null) invalid.Add("pickupPointId");
        invalid.AddRange(Flt.Domain.Pickup.PickupRules.ParseSlot(request.Date, request.Start, out _, out _));
        if (request.Items is not { Length: > 0 }) invalid.Add("items");
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Revisa los campos marcados.", new { fields = invalid.Distinct().ToArray() });

        // Solo productos activos de electrónicos, de 1 a 10 unidades. Los precios y el total nunca vienen del cliente.
        var lines = await cart.ResolveAsync(request.Items, cancellationToken);
        var accounts = await ActiveAccountsAsync(cancellationToken);
        // TIE-02: sin cuentas activas no hay a dónde transferir, y la opción no se ofrece.
        if (payment == PaymentMethod.Transfer && accounts.Accounts.Count == 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Por ahora no recibimos transferencias. Elige pagar en efectivo al recoger.", new { fields = new[] { "paymentMethod" } });

        var shortages = lines.Where(l => l.Quantity > l.Product.Stock).Select(l => new StockShortageDto(l.Product.Id, l.Product.Name, Math.Max(l.Product.Stock, 0))).ToList();
        if (shortages.Count > 0) throw InsufficientStock(shortages);

        var now = clock.UtcNow.UtcDateTime;
        var orderId = Guid.NewGuid();
        PickupReservation reservation;
        int number;
        Order order;
        // TIE-05: la hora, la orden y la existencia se guardan juntas en el turno del punto; si algo falla, no queda nada.
        await using (var scope = await pickup.BeginReservationAsync(request.PickupPointId!.Value, cancellationToken))
        {
            reservation = await pickup.ReserveAsync(request.PickupPointId.Value, request.Date, request.Start, orderId, cancellationToken);

            var name = RepairRequestRules.Clean(request.Name);
            var phone = RepairRequestRules.NormalizePhone(request.Phone)!;
            var email = (request.Email ?? "").Trim();
            var customer = await orders.FindCustomerByEmailAsync(email.ToLowerInvariant(), cancellationToken);
            if (customer is null)
            {
                customer = Customer.Create(name, phone, email);
                orders.AddCustomer(customer);
            }
            else
            {
                customer.Update(name, phone, email);
            }

            number = await orders.NextNumberAsync(cancellationToken);
            order = Order.CreateStore(
                orderId, number, channel, customer.Id, reservation.Point.Id, reservation.StartUtc,
                StoreOrderRules.Total(lines.Select(l => (l.Quantity, l.Product.Price))), payment!.Value, RepairRequestRules.TermsVersion, NewTrackingCode(), now);
            orders.AddOrder(order);
            foreach (var line in lines)
                orders.AddLine(OrderLine.Create(orderId, line.Product.Id, line.Product.Name, line.Quantity, line.Product.Price, 0));

            // TIE-05: la última unidad la obtiene uno solo: el UPDATE condicionado baja la existencia solo si alcanza.
            if (await orders.DeductStockAsync(lines.Select(l => (l.Product.Id, l.Quantity)).ToList(), cancellationToken) is { } lacking)
                throw await LackingAsync(lacking, lines, cancellationToken);

            await orders.SaveAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        await NotifyAsync(orderId, cancellationToken);
        var (day, minute) = LocalTime.FromUtc(reservation.StartUtc);
        var lineDtos = lines.OrderBy(l => l.Product.Name).Select(l => new OrderLineDto(l.Product.Name, l.Quantity, l.Product.Price, l.Product.Price * l.Quantity)).ToList();
        return new StoreOrderCreatedDto(
            orderId, RepairRequestRules.FormatNumber(number), order.Status.ToString(), order.TrackingCode, order.Total!.Value, order.PaymentMethod.ToString(),
            new StorePickupDto(reservation.Point.Id, reservation.Point.Name, reservation.Point.Address, $"{day:yyyy-MM-dd}", Hour(minute), Hour(minute + 60)),
            lineDtos, payment == PaymentMethod.Transfer ? accounts : null, DateTime.SpecifyKind(order.ReleaseAtUtc!.Value, DateTimeKind.Utc));
    }

    public Task<TransferAccountsDto> ListTransferAccountsAsync(CancellationToken cancellationToken) => ActiveAccountsAsync(cancellationToken);

    public async Task<int> ReleaseDueAsync(CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var released = 0;
        foreach (var order in await orders.ListPendingStoreOrdersPickedUpBeforeForUpdateAsync(now.AddHours(-StoreOrderRules.ReleaseHours), cancellationToken))
        {
            if (!StoreOrderRules.IsDueForRelease(order.Type, order.Status, order.PickupAtUtc, now)) continue;
            order.Cancel(now);
            // Quien devuelve la existencia es quien avisa: dos pasadas a la vez no mandan dos correos.
            if (!await orders.SaveCancelledStoreOrderAsync(order, cancellationToken)) continue;
            released++;
            await NotifyReleasedAsync(order, cancellationToken);
        }

        return released;
    }

    private async Task<TransferAccountsDto> ActiveAccountsAsync(CancellationToken cancellationToken)
        => new((await settings.ListBankAccountsAsync(cancellationToken)).Where(a => a.IsActive).Select(a => new TransferAccountDto(a.Bank, a.Holder, a.Number)).ToList());

    /// <summary>Otra orden se llevó la existencia entre la revisión y el descuento: se dice cuántas quedan ahora.</summary>
    private async Task<ApiException> LackingAsync(Guid productId, IReadOnlyList<CartLine> lines, CancellationToken cancellationToken)
    {
        var line = lines.Single(l => l.Product.Id == productId);
        var current = (await orders.ListProductsAsync([productId], cancellationToken)).SingleOrDefault();
        return InsufficientStock([new StockShortageDto(productId, line.Product.Name, Math.Max(current?.Stock ?? 0, 0))]);
    }

    private static ApiException InsufficientStock(IReadOnlyList<StockShortageDto> shortages)
    {
        var text = string.Join("; ", shortages.Select(s => s.Available == 0 ? $"{s.Name}: agotado" : $"{s.Name}: quedan {s.Available}"));
        return new ApiException(HttpStatusCode.Conflict, ErrorCodes.InsufficientStock, $"No hay existencia suficiente. {text}.", new { lines = shortages });
    }

    private async Task NotifyAsync(Guid orderId, CancellationToken cancellationToken)
    {
        // La orden ya existe: si un correo no se puede poner en la cola, se avisa en el registro y no se pierde la compra.
        try
        {
            var order = await orders.FindOrderAsync(orderId, cancellationToken);
            var customer = order is null ? null : await orders.FindCustomerAsync(order.CustomerId, cancellationToken);
            if (customer is not null) await emails.EnqueueAsync(EmailTemplate.OrderReceived, customer.Email, EmailReferenceType.Order, orderId, cancellationToken);

            foreach (var salesperson in (await users.ListAsync(cancellationToken)).Where(u => u.IsActive && u.Role == Role.Salesperson))
                await emails.EnqueueAsync(EmailTemplate.NewOrder, salesperson.Email, EmailReferenceType.Order, orderId, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "La orden {OrderId} se creó, pero no se pudieron poner sus correos en la cola.", orderId);
        }
    }

    private async Task NotifyReleasedAsync(Order order, CancellationToken cancellationToken)
    {
        try
        {
            var customer = await orders.FindCustomerAsync(order.CustomerId, cancellationToken);
            if (customer is not null) await emails.EnqueueAsync(EmailTemplate.StoreOrderReleased, customer.Email, EmailReferenceType.Order, order.Id, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "La orden {OrderId} se liberó, pero no se pudo poner su correo en la cola.", order.Id);
        }
    }

    private static string Hour(int minute) => $"{minute / 60:00}:{minute % 60:00}";

    private static string NewTrackingCode() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}
