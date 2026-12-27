namespace Flt.Domain.Orders;

/// <summary>Los datos de una orden de tienda tal como llegan, para revisarlos (TIE-02, SEG-05, SEG-06). El punto y la hora se revisan aparte, contra las horas publicadas.</summary>
public sealed record StoreOrderInput(string? Name, string? Phone, string? Email, PaymentMethod? PaymentMethod, bool AcceptedTerms);

/// <summary>Las reglas de la orden de tienda (025): sin base de datos ni reloj.</summary>
public static class StoreOrderRules
{
    public const int MaxQuantityPerLine = 10;
    public const int MaxLines = 20;

    /// <summary>TIE-07: horas después de la hora de recogida en que lo que no se recoge se libera.</summary>
    public const int ReleaseHours = 48;

    /// <summary>El cliente cancela hasta estas horas antes de la hora de recogida (como en CIT-09).</summary>
    public const int CustomerCancellationHours = 6;

    /// <summary>Los campos con problema, en el orden de la pantalla. Reutiliza las reglas de 012 para el cliente, el pago y los términos.</summary>
    public static IReadOnlyList<string> InvalidFields(StoreOrderInput input)
    {
        var bad = new List<string>();
        if (RepairRequestRules.Clean(input.Name).Length is 0 or > RepairRequestRules.MaxNameLength) bad.Add("name");
        if (RepairRequestRules.NormalizePhone(input.Phone) is null) bad.Add("phone");
        if (!RepairRequestRules.IsValidOptionalEmail(input.Email)) bad.Add("email");
        if (input.PaymentMethod is null) bad.Add("paymentMethod");
        if (!input.AcceptedTerms) bad.Add("acceptedTerms");
        return bad;
    }

    public static bool IsValidQuantity(int quantity) => quantity is >= 1 and <= MaxQuantityPerLine;

    /// <summary>Lo que cuestan los electrónicos, al precio del momento. No hay visita, distancia ni instalación.</summary>
    public static decimal Total(IEnumerable<(int Quantity, decimal UnitPrice)> lines) => lines.Sum(l => l.UnitPrice * l.Quantity);

    /// <summary>TIE-07: la hora en que la orden se libera. A las 48 horas exactas ya; un segundo antes, no.</summary>
    public static DateTime ReleaseAt(DateTime pickupAtUtc) => pickupAtUtc.AddHours(ReleaseHours);

    /// <summary>TIE-07: una orden de tienda pendiente cuyo plazo ya llegó. Las entregadas o canceladas no se tocan.</summary>
    public static bool IsDueForRelease(OrderType type, OrderStatus status, DateTime? pickupAtUtc, DateTime nowUtc)
        => type == OrderType.Store && status == OrderStatus.Pending && pickupAtUtc is { } pickup && nowUtc >= ReleaseAt(pickup);

    /// <summary>El cliente cancela una orden de tienda pendiente si faltan al menos 6 horas para la recogida; con 5 h 59 min ya no.</summary>
    public static bool CanBeCancelledByCustomer(OrderStatus status, DateTime? pickupAtUtc, DateTime nowUtc)
        => status == OrderStatus.Pending && pickupAtUtc is { } pickup && pickup - nowUtc >= TimeSpan.FromHours(CustomerCancellationHours);
}
