using System.Net;
using Flt.Application.Common;
using Flt.Application.Orders;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;

namespace Flt.Application.Invoices;

public sealed class InvoiceDocumentBuilder(IInvoiceStore invoices, IOrderStore orders, IInvoicePdfGenerator generator) : IInvoiceDocumentBuilder
{
    public async Task<InvoiceDocument> BuildAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindAsync(invoiceId, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.InvoiceNotFound, "No encontramos esa factura.");
        var number = InvoiceMath.FormatNumber(invoice.Number ?? throw new InvalidOperationException("La factura aún no tiene número."));
        var lines = (await invoices.ListLinesAsync(invoiceId, cancellationToken)).OrderBy(l => l.Position)
            .Select(l => new InvoicePdfLine(l.Description, l.Quantity, l.UnitPrice, l.Total)).ToList();
        var payments = (await invoices.ListPaymentsAsync(invoiceId, cancellationToken))
            .Select(p => new InvoicePdfPayment(InvoiceTexts.PaymentText(p.Method), p.Amount, InvoiceTexts.LocalDate(p.CreatedAtUtc))).ToList();
        var order = invoice.OrderId is { } orderId ? await orders.FindOrderAsync(orderId, cancellationToken) : null;

        var model = new InvoicePdfModel(
            number, InvoiceTexts.StatusText(invoice.Status), InvoiceTexts.LocalDate(invoice.IssuedAtUtc ?? invoice.CreatedAtUtc),
            invoice.BusinessName ?? "FLT Technologies", invoice.BusinessEmail, invoice.BusinessPhone, invoice.BusinessAddress,
            invoice.CustomerName ?? "", invoice.CustomerEmail ?? "", InvoiceTexts.Phone(invoice.CustomerPhone), InvoiceTexts.ServiceText(invoice.Type),
            order is null ? null : RepairRequestRules.FormatNumber(order.Number),
            lines, invoice.Subtotal, invoice.TravelFee, invoice.Discount, invoice.EvaluationDiscount, invoice.Total,
            payments, invoice.PaidAmount, invoice.Balance,
            invoice.WarrantyTitle ?? Warranty.TitleOf(invoice.Type), invoice.WarrantyText ?? Warranty.NoWarrantyText, invoice.VoidReason);
        return new InvoiceDocument(model, generator.Generate(model), $"factura-{number}.pdf");
    }
}
