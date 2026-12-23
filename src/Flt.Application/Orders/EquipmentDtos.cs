namespace Flt.Application.Orders;

/// <summary>Una línea del carrito: el equipo y cuántas unidades. El precio, el nombre y los minutos de instalación los pone el servidor.</summary>
public sealed record CartLineDto(Guid ProductId, int Quantity);

/// <summary>
/// La compra de equipos con instalación (EQU-03). Igual que la reparación, sin marca ni síntomas y con <c>Items</c>.
/// <c>HoldId</c> es la hora apartada con la duración de la instalación; sin ella no se crea la cita.
/// </summary>
public sealed record CreateEquipmentOrderRequest(
    string? Address, string? City, string? Reference, double? Latitude, double? Longitude, Guid? HoldId,
    string? Name, string? Phone, string? Email, string? PaymentMethod, bool AcceptedTerms, CartLineDto[]? Items);

/// <summary>Una línea de una orden de equipos, con el precio del momento (<c>Subtotal</c> = unidades × precio).</summary>
public sealed record OrderLineDto(string Name, int Quantity, decimal UnitPrice, decimal Subtotal);

/// <summary>Un equipo que no alcanza: <c>Available</c> es cuántas unidades quedan.</summary>
public sealed record StockShortageDto(Guid ProductId, string Name, int Available);
