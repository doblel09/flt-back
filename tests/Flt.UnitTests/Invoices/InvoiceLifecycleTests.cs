using Flt.Domain.Invoices;

namespace Flt.UnitTests.Invoices;

/// <summary>FAC-05, FAC-06 y FAC-07: solo el borrador se edita; emitir congela; anular conserva el número.</summary>
public class InvoiceLifecycleTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    private static Invoice Draft()
    {
        var invoice = Invoice.CreateDraft(Guid.NewGuid(), InvoiceType.Electronics, null, Now);
        invoice.SaveDraft(null, "Ana Pérez", "ana@correo.com", "8095550100", subtotal: 3580m, travelFee: 0m, discount: 0m, evaluationDiscount: 0m, includeWarranty: false);
        return invoice;
    }

    private static void Issue(Invoice invoice) => invoice.Issue(1, null, new BusinessSnapshot("FLT", null, null, null), "Garantía", "Se vende sin garantía.", Now);

    [Fact]
    public void A_new_draft_has_no_number_and_a_total()
    {
        var invoice = Draft();

        Assert.Equal(InvoiceStatus.Draft, invoice.Status);
        Assert.Null(invoice.Number);
        Assert.Equal(3580m, invoice.Total);
    }

    [Fact]
    public void FAC_05_issuing_gives_the_number_and_freezes_the_document()
    {
        var invoice = Draft();
        Issue(invoice);

        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        Assert.Equal(1, invoice.Number);
        Assert.Equal("Se vende sin garantía.", invoice.WarrantyText);
        Assert.Throws<InvalidOperationException>(() => invoice.SaveDraft(null, "Otra", "x@y.com", "8095550100", 1m, 0m, 0m, 0m, false));
        Assert.Throws<InvalidOperationException>(() => Issue(invoice));
    }

    [Fact]
    public void FAC_06_payments_move_the_status_by_the_balance()
    {
        var invoice = Draft();
        Issue(invoice);

        invoice.ApplyPayment(2000m);
        Assert.Equal(InvoiceStatus.PartiallyPaid, invoice.Status);
        Assert.Equal(1580m, invoice.Balance);

        invoice.ApplyPayment(1580m);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Equal(0m, invoice.Balance);
    }

    [Fact]
    public void FAC_06_a_payment_cannot_exceed_the_balance_nor_reach_a_draft()
    {
        var invoice = Draft();
        Assert.Throws<InvalidOperationException>(() => invoice.ApplyPayment(100m));
        Issue(invoice);
        Assert.Throws<InvalidOperationException>(() => invoice.ApplyPayment(3580.01m));
    }

    [Fact]
    public void FAC_07_voiding_keeps_the_number_and_needs_a_reason()
    {
        var invoice = Draft();
        Issue(invoice);

        Assert.Throws<ArgumentException>(() => invoice.Void("  ", Now));
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);

        invoice.Void("Error en el cliente", Now);
        Assert.Equal(InvoiceStatus.Voided, invoice.Status);
        Assert.Equal(1, invoice.Number);
        Assert.Equal("Error en el cliente", invoice.VoidReason);
        Assert.Throws<InvalidOperationException>(() => invoice.Void("otra vez", Now));
        Assert.Throws<InvalidOperationException>(() => invoice.ApplyPayment(10m));
    }
}
