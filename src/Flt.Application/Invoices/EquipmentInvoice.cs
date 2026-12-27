using Flt.Domain.Invoices;
using Flt.Domain.Orders;

namespace Flt.Application.Invoices;

public sealed partial class InvoiceService
{
    /// <summary>
    /// EQU-07 (022): la factura NewEquipment de una compra de equipos, emitida con el pago inicial como su primer pago. No guarda: quien la
    /// pide guarda junto con la orden, para que todo sea o nada. Las líneas son las de la orden con su precio del momento y la distancia es
    /// la tarifa de la orden. La existencia no se descuenta otra vez: la orden ya la bajó (020, 021).
    /// </summary>
    public async Task<Invoice> IssueForEquipmentOrderAsync(Order order, IReadOnlyList<OrderLine> orderLines, decimal initialAmount, PaymentMethod method, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        // Se revisan como líneas en blanco: un producto desactivado después de la compra no debe impedir facturar lo que el cliente ya pidió.
        var checkedLines = orderLines.Select(l => new InvoiceLineRequest(l.ProductName, l.Quantity, l.UnitPrice)).ToList();
        var input = new Input(null, null, null, checkedLines, 0m, order.DistanceFee ?? 0m, null);
        var computed = await ComputeAsync(InvoiceType.NewEquipment, order, id, input, forIssue: true, cancellationToken);
        if (InvoiceMath.Total(computed.Subtotal, computed.TravelFee, computed.Discount, computed.EvaluationDiscount) != order.Total)
            throw Invalid("lines");

        var customerId = order.CustomerId;
        var profile = await settings.GetBusinessAsync(cancellationToken);
        var now = clock.UtcNow.UtcDateTime;
        var warrantyText = computed.IncludeWarranty ? computed.Warranty.BuildText(Flt.Domain.Agenda.LocalTime.FromUtc(now).Day) : Warranty.NoWarrantyText;

        var invoice = Invoice.CreateDraft(id, InvoiceType.NewEquipment, order.Id, now);
        Apply(invoice, computed with { CustomerId = customerId });
        var number = await invoices.NextNumberAsync(cancellationToken);
        invoice.Issue(number, customerId, new BusinessSnapshot(profile.Name, profile.Email, profile.Phone, profile.InvoiceAddress), computed.Warranty.Title, warrantyText, now);
        invoice.ApplyPayment(initialAmount);

        invoices.AddInvoice(invoice);
        invoices.AddLines(orderLines.Select((l, i) => InvoiceLine.CreateFromProduct(id, i, l.ProductId, l.ProductName, l.Quantity, l.UnitPrice)));
        invoices.AddPayment(Payment.CreateForOrderAndInvoice(order.Id, id, initialAmount, method, currentUser.UserId, now));
        audit.Record(Entity, id.ToString(), "Issued", null, InvoiceMath.FormatNumber(number));
        audit.Record(Entity, id.ToString(), "PaymentRegistered", null, initialAmount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        return invoice;
    }
}
