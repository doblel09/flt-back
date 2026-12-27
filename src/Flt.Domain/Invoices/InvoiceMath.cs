namespace Flt.Domain.Invoices;

/// <summary>Los tipos de factura: cada factura tiene uno solo (FAC-01).</summary>
public enum InvoiceType { Repair, NewEquipment, Electronics }

public enum InvoiceStatus { Draft, Issued, PartiallyPaid, Paid, Voided }

/// <summary>Las cuentas de una factura: se hacen aquí para que el servidor sea el único que calcula (FAC-03, FAC-04, FAC-06).</summary>
public static class InvoiceMath
{
    public const decimal MaxAmount = 99_999_999m;

    public static decimal Subtotal(IEnumerable<(int Quantity, decimal UnitPrice)> lines) => lines.Sum(l => l.Quantity * l.UnitPrice);

    /// <summary>El monto sobre el que se descuenta: las líneas más la distancia de la compra de equipos.</summary>
    public static decimal Amount(decimal subtotal, decimal travelFee) => subtotal + travelFee;

    /// <summary>FAC-03: el descuento no puede ser negativo ni mayor que el monto.</summary>
    public static bool DiscountIsAllowed(decimal amount, decimal discount) => discount >= 0 && discount <= amount;

    /// <summary>FAC-04: la visita pagada se descuenta completa (sin dejar el total en negativo); sin pago no se cobra aparte.</summary>
    public static decimal EvaluationDiscount(decimal amountAfterDiscount, decimal visitFee, bool visitPaid)
        => visitPaid && visitFee > 0 ? Math.Min(visitFee, Math.Max(amountAfterDiscount, 0m)) : 0m;

    /// <summary>FAC-03: total = líneas + distancia − descuento − descuento de la evaluación.</summary>
    public static decimal Total(decimal subtotal, decimal travelFee, decimal discount, decimal evaluationDiscount)
        => subtotal + travelFee - discount - evaluationDiscount;

    /// <summary>FAC-06: pagada si el saldo es cero, pago parcial si hubo algún pago, emitida si no.</summary>
    public static InvoiceStatus StatusFor(decimal total, decimal paid)
        => paid >= total ? InvoiceStatus.Paid : paid > 0 ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Issued;

    /// <summary>Cero o más, hasta dos decimales y con un tope, para que un error de dedo no llegue a la base.</summary>
    public static bool IsMoney(decimal amount) => amount is >= 0 and <= MaxAmount && decimal.Round(amount, 2) == amount;

    /// <summary>1 se muestra «0001».</summary>
    public static string FormatNumber(int number) => number.ToString("0000");
}
