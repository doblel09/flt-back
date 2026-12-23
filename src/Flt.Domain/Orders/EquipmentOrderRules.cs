namespace Flt.Domain.Orders;

/// <summary>Los datos de una compra de equipos tal como llegan, para revisarlos (EQU-02, SEG-05, SEG-06).</summary>
public sealed record EquipmentOrderInput(
    string? Address, string? City, double? Latitude, double? Longitude, string? Name, string? Phone, string? Email, PaymentMethod? PaymentMethod, bool AcceptedTerms);

/// <summary>Una línea del carrito ya resuelta: unidades, precio e instalación de cada una.</summary>
public sealed record CartLineFacts(int Quantity, decimal UnitPrice, int InstallMinutes);

/// <summary>Las reglas de una compra con instalación (EQU-02 a EQU-04): sin base de datos ni reloj.</summary>
public static class EquipmentOrderRules
{
    public const int MaxQuantityPerLine = 10;
    public const int MaxLines = 20;

    /// <summary>Los campos con problema, en el orden de la pantalla. Reutiliza las reglas de 012 para dirección, cliente, pago y términos.</summary>
    public static IReadOnlyList<string> InvalidFields(EquipmentOrderInput input)
    {
        var bad = new List<string>();
        if (RepairRequestRules.Clean(input.Address).Length is 0 or > RepairRequestRules.MaxAddressLength) bad.Add("address");
        if (RepairRequestRules.Clean(input.City).Length is 0 or > RepairRequestRules.MaxCityLength) bad.Add("city");
        if (input.Latitude is not (>= -90 and <= 90) || input.Longitude is not (>= -180 and <= 180)) bad.Add("location");
        if (RepairRequestRules.Clean(input.Name).Length is 0 or > RepairRequestRules.MaxNameLength) bad.Add("name");
        if (RepairRequestRules.NormalizePhone(input.Phone) is null) bad.Add("phone");
        if (!RepairRequestRules.IsValidEmail(input.Email)) bad.Add("email");
        if (input.PaymentMethod is null) bad.Add("paymentMethod");
        if (!input.AcceptedTerms) bad.Add("acceptedTerms");
        return bad;
    }

    public static bool IsValidQuantity(int quantity) => quantity is >= 1 and <= MaxQuantityPerLine;

    /// <summary>EQU-04: la suma de los minutos de instalación de cada unidad.</summary>
    public static int InstallMinutes(IEnumerable<CartLineFacts> lines) => lines.Sum(l => l.InstallMinutes * l.Quantity);

    /// <summary>Lo que cuestan los equipos, al precio del momento.</summary>
    public static decimal Subtotal(IEnumerable<CartLineFacts> lines) => lines.Sum(l => l.UnitPrice * l.Quantity);

    /// <summary>EQU-03: equipos + tarifa por distancia. No suma tarifa base.</summary>
    public static decimal Total(IEnumerable<CartLineFacts> lines, decimal distanceFee) => Subtotal(lines) + distanceFee;
}
