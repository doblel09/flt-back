using System.Globalization;
using Flt.Domain.Agenda;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;

namespace Flt.Application.Invoices;

/// <summary>Los textos de una factura que comparten el PDF y el correo.</summary>
public static class InvoiceTexts
{
    public const string NotFiscal = "Este documento no es un comprobante fiscal.";

    /// <summary>«RD$3,580», o «RD$3,580.50» si lleva centavos.</summary>
    public static string Money(decimal amount)
        => "RD$" + amount.ToString(amount % 1 == 0 ? "N0" : "N2", CultureInfo.InvariantCulture);

    public static string StatusText(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Draft => "Borrador",
        InvoiceStatus.Issued => "Emitida",
        InvoiceStatus.PartiallyPaid => "Pago parcial",
        InvoiceStatus.Paid => "Pagada",
        _ => "Anulada",
    };

    public static string ServiceText(InvoiceType type) => type switch
    {
        InvoiceType.Repair => "Reparación de intercomunicador",
        InvoiceType.NewEquipment => "Compra de equipos con instalación",
        _ => "Venta de electrónicos",
    };

    public static string PaymentText(PaymentMethod method) => method == PaymentMethod.Cash ? "Pagado en efectivo" : "Pagado por transferencia";

    /// <summary>«23 de diciembre de 2026», en hora de Santo Domingo.</summary>
    public static string LocalDate(DateTime utc)
    {
        string[] months = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
        var day = LocalTime.FromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).Day;
        return $"{day.Day} de {months[day.Month - 1]} de {day.Year}";
    }

    /// <summary>«8295550101» se muestra «829-555-0101».</summary>
    public static string Phone(string? phone)
        => phone is { Length: 10 } ? $"{phone[..3]}-{phone[3..6]}-{phone[6..]}" : phone ?? "";
}
