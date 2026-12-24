using System.Net;
using System.Security.Cryptography;
using Flt.Application.Agenda;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Application.Passwords;
using Flt.Application.Visits;
using Flt.Domain;
using Flt.Domain.Orders;
using Microsoft.Extensions.Logging;

namespace Flt.Application.Orders;

public sealed class EquipmentOrderService(
    IOrderStore orders, IEquipmentCart cart, IVisitQuoteService quotes, IAgendaService agenda, IEmailQueue emails,
    IUserDirectory users, IClock clock, ILogger<EquipmentOrderService> logger) : IEquipmentOrderService
{
    public async Task<OrderCreatedDto> CreateAsync(CreateEquipmentOrderRequest request, OrderChannel channel, CancellationToken cancellationToken)
    {
        var payment = Enum.TryParse<PaymentMethod>(request.PaymentMethod, true, out var parsedPayment) && Enum.IsDefined(parsedPayment) ? parsedPayment : (PaymentMethod?)null;
        var invalid = EquipmentOrderRules.InvalidFields(new EquipmentOrderInput(
            request.Address, request.City, request.Latitude, request.Longitude, request.Name, request.Phone, request.Email, payment, request.AcceptedTerms)).ToList();
        // Sin este tope, una referencia larga pasaba la revisión y PostgreSQL la rechazaba al guardar (error 500).
        if (RepairRequestRules.Clean(request.Reference).Length > RepairRequestRules.MaxReferenceLength) invalid.Add("reference");
        if (request.Items is not { Length: > 0 }) invalid.Add("items");
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Revisa los campos marcados.", new { fields = invalid.Distinct().ToArray() });

        // EQU-02: solo equipos del catálogo, de 1 a 10 unidades, con minutos de instalación. Lanza si algo no cumple.
        var lines = await cart.ResolveAsync(request.Items, cancellationToken);
        var shortages = lines.Where(l => l.Quantity > l.Product.Stock).Select(l => new StockShortageDto(l.Product.Id, l.Product.Name, Math.Max(l.Product.Stock, 0))).ToList();
        var duration = EquipmentOrderRules.InstallMinutes(lines.Select(l => l.Facts));

        // EQU-03 y EQU-06: el cobro se calcula aquí, nunca viene del cliente. Solo se mide la distancia (cobertura); no se cobra.
        var quote = await quotes.QuoteAsync(new QuoteVisitRequest(request.Latitude, request.Longitude, QuoteVisitRequest.EquipmentPurpose), cancellationToken);
        if (quote.Status == nameof(Domain.Visits.VisitQuoteStatus.OutOfZone))
            throw new ApiException(HttpStatusCode.UnprocessableEntity, ErrorCodes.OutOfZone,
                $"Esa dirección queda a más de {quote.CoverageKm} km. Escríbenos por WhatsApp para coordinar.", new { whatsApp = quote.WhatsApp, coverageKm = quote.CoverageKm });

        var covered = quote.Status == nameof(Domain.Visits.VisitQuoteStatus.Covered);
        if (covered && request.HoldId is null)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Elige la hora de tu instalación.", new { fields = new[] { "holdId" } });
        if (shortages.Count > 0) throw InsufficientStock(shortages);

        var now = clock.UtcNow.UtcDateTime;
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

        var orderId = Guid.NewGuid();
        var number = await orders.NextNumberAsync(cancellationToken);
        var reference = RepairRequestRules.Clean(request.Reference);
        var order = Order.CreateEquipment(
            orderId, number, channel, customer.Id, RepairRequestRules.Clean(request.Address), RepairRequestRules.Clean(request.City),
            reference.Length == 0 ? null : reference, request.Latitude!.Value, request.Longitude!.Value,
            covered ? quote.DistanceKm : null, covered ? 0m : null, // EQU-06: sin tarifa por distancia
            covered ? EquipmentOrderRules.Total(lines.Select(l => l.Facts)) : null,
            payment!.Value, RepairRequestRules.TermsVersion, NewTrackingCode(), now);
        orders.AddOrder(order);
        foreach (var line in lines)
            orders.AddLine(OrderLine.Create(orderId, line.Product.Id, line.Product.Name, line.Quantity, line.Product.Price, line.Product.InstallMinutes));

        // EQU-05, todo o nada: la existencia baja en la misma transacción que confirma la hora (o que guarda la orden sin cita).
        var deductions = lines.Select(l => (l.Product.Id, l.Quantity)).ToList();
        AppointmentDto? appointment = null;
        if (covered)
        {
            appointment = await agenda.ConfirmHoldAsync(request.HoldId!.Value, orderId, cancellationToken, duration, async ct =>
            {
                if (await orders.DeductStockAsync(deductions, ct) is { } lacking) throw await LackingAsync(lacking, lines, ct);
            });
        }
        else if (await orders.SaveDeductingStockAsync(deductions, cancellationToken) is { } lacking)
        {
            throw await LackingAsync(lacking, lines, cancellationToken);
        }

        await NotifyAsync(orderId, cancellationToken);
        return new OrderCreatedDto(orderId, RepairRequestRules.FormatNumber(number), order.Status.ToString(), order.TrackingCode, order.Total, appointment);
    }

    /// <summary>Otra orden se llevó la existencia entre la revisión y el descuento: se dice cuántas quedan ahora.</summary>
    private async Task<ApiException> LackingAsync(Guid productId, IReadOnlyList<CartLine> lines, CancellationToken cancellationToken)
    {
        var line = lines.Single(l => l.Product.Id == productId);
        var current = (await orders.ListProductsAsync([productId], cancellationToken)).SingleOrDefault();
        return InsufficientStock([new StockShortageDto(productId, line.Product.Name, Math.Max(current?.Stock ?? 0, 0))]);
    }

    private static ApiException InsufficientStock(IReadOnlyList<StockShortageDto> shortages)
    {
        var text = string.Join("; ", shortages.Select(s => s.Available == 0 ? $"{s.Name}: ya no quedan" : $"{s.Name}: quedan {s.Available}"));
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

            foreach (var technician in (await users.ListAsync(cancellationToken)).Where(u => u.IsActive && u.Role == Role.Technician))
                await emails.EnqueueAsync(EmailTemplate.NewOrder, technician.Email, EmailReferenceType.Order, orderId, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "La orden {OrderId} se creó, pero no se pudieron poner sus correos en la cola.", orderId);
        }
    }

    private static string NewTrackingCode() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}
