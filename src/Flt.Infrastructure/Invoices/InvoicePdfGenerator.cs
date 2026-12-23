using Flt.Application.Invoices;

namespace Flt.Infrastructure.Invoices;

/// <summary>
/// La factura en PDF (diseño factura): negocio con su dirección completa, cliente, líneas, totales, pagos, garantía congelada y la nota
/// de que no es un comprobante fiscal. La dirección completa del negocio sale solo aquí (TAR-07).
/// </summary>
public sealed class InvoicePdfGenerator : IInvoicePdfGenerator
{
    private const double Left = 48;
    private const double Right = PdfWriter.PageWidth - 48;
    private const double Bottom = PdfWriter.PageHeight - 60;
    private const string Navy = "0.016 0.078 0.235";
    private const string Blue = "0.016 0.235 0.784";
    private const string Gray = "0.333 0.38 0.478";
    private const string Pale = "0.91 0.933 1";

    public byte[] Generate(InvoicePdfModel m)
    {
        var pdf = new PdfWriter();
        var page = pdf.AddPage();
        var y = 48.0;

        // Cabecera: el negocio a la izquierda; el número y la fecha a la derecha.
        page.Text(Left, y, m.BusinessName, 18, bold: true, color: Navy);
        page.Text(Right, y, $"Factura {m.Number}", 18, bold: true, color: Blue, alignRight: true);
        y += 26;
        var contact = new[] { m.BusinessEmail, m.BusinessPhone }.Where(s => !string.IsNullOrWhiteSpace(s));
        if (contact.Any()) { page.Text(Left, y, string.Join("   ", contact), 10, color: Gray); y += 14; }
        if (!string.IsNullOrWhiteSpace(m.BusinessAddress)) { page.Text(Left, y, m.BusinessAddress!, 10, color: Gray); y += 14; }
        page.Text(Right, 78, m.IssuedDate, 10, color: Gray, alignRight: true);
        page.Text(Right, 92, m.StatusText, 10, bold: true, color: Navy, alignRight: true);
        y = Math.Max(y, 112) + 8;
        page.Line(Left, y, Right, y);
        y += 16;

        // Cliente y servicio.
        page.Text(Left, y, "Cliente", 9, bold: true, color: Gray);
        page.Text(300, y, "Servicio", 9, bold: true, color: Gray);
        y += 14;
        var clientTop = y;
        foreach (var line in new[] { m.CustomerName, m.CustomerEmail, m.CustomerPhone }.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            page.Text(Left, y, line, 11, color: Navy);
            y += 15;
        }

        page.Text(300, clientTop, m.ServiceText, 11, color: Navy);
        if (m.OrderNumber is not null) page.Text(300, clientTop + 15, $"Orden {m.OrderNumber}", 11, color: Gray);
        y += 10;

        // Tabla de líneas.
        page.Rect(Left, y, Right - Left, 22, Pale);
        page.Text(Left + 8, y + 6, "Descripción", 9, bold: true, color: Navy);
        page.Text(350, y + 6, "Cantidad", 9, bold: true, color: Navy, alignRight: true);
        page.Text(440, y + 6, "Precio", 9, bold: true, color: Navy, alignRight: true);
        page.Text(Right - 8, y + 6, "Total", 9, bold: true, color: Navy, alignRight: true);
        y += 30;
        foreach (var line in m.Lines)
        {
            var wrapped = Helvetica.Wrap(line.Description, 11, false, 270);
            if (y + wrapped.Count * 14 > Bottom - 160) { page = pdf.AddPage(); y = 48; }
            page.Text(350, y, line.Quantity.ToString(), 11, alignRight: true);
            page.Text(440, y, InvoiceTexts.Money(line.UnitPrice), 11, alignRight: true);
            page.Text(Right - 8, y, InvoiceTexts.Money(line.Total), 11, alignRight: true);
            foreach (var part in wrapped)
            {
                page.Text(Left + 8, y, part, 11);
                y += 14;
            }

            y += 4;
            page.Line(Left, y, Right, y);
            y += 10;
        }

        // Totales.
        if (y > Bottom - 170) { page = pdf.AddPage(); y = 48; }
        y += 4;
        y = Row(page, y, "Subtotal", InvoiceTexts.Money(m.Subtotal));
        if (m.TravelFee > 0) y = Row(page, y, "Distancia", InvoiceTexts.Money(m.TravelFee));
        if (m.EvaluationDiscount > 0) y = Row(page, y, "Descuento por evaluación", "-" + InvoiceTexts.Money(m.EvaluationDiscount));
        if (m.Discount > 0) y = Row(page, y, "Descuento", "-" + InvoiceTexts.Money(m.Discount));
        page.Line(300, y, Right, y);
        y += 8;
        y = Row(page, y, "Total", InvoiceTexts.Money(m.Total), bold: true, size: 13);
        foreach (var payment in m.Payments) y = Row(page, y, payment.Method + " (" + payment.Date + ")", InvoiceTexts.Money(payment.Amount));
        y = Row(page, y, "Saldo pendiente", InvoiceTexts.Money(m.Balance), bold: true);
        y += 12;

        // Anulación, garantía y nota fiscal.
        if (m.VoidReason is not null)
        {
            page.Text(Left, y, "Factura anulada", 11, bold: true, color: "0.7 0.15 0.12");
            y += 15;
            foreach (var part in Helvetica.Wrap("Motivo: " + m.VoidReason, 10, false, Right - Left)) { page.Text(Left, y, part, 10, color: Gray); y += 13; }
            y += 8;
        }

        var warrantyLines = Helvetica.Wrap(m.WarrantyText, 10, false, Right - Left - 24);
        var boxHeight = 34 + warrantyLines.Count * 13;
        if (y + boxHeight + 40 > PdfWriter.PageHeight - 40) { page = pdf.AddPage(); y = 48; }
        page.Rect(Left, y, Right - Left, boxHeight, Pale);
        page.Text(Left + 12, y + 10, m.WarrantyTitle, 11, bold: true, color: Navy);
        var textY = y + 28;
        foreach (var part in warrantyLines) { page.Text(Left + 12, textY, part, 10, color: Navy); textY += 13; }
        y += boxHeight + 16;
        page.Text(Left, y, InvoiceTexts.NotFiscal, 9, color: Gray);

        return pdf.ToBytes();
    }

    private static double Row(PdfPage page, double y, string label, string value, bool bold = false, double size = 11)
    {
        page.Text(300, y, label, size, bold, bold ? Navy : Gray);
        page.Text(Right - 8, y, value, size, bold, Navy, alignRight: true);
        return y + size + 6;
    }
}
