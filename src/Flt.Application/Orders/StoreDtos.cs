namespace Flt.Application.Orders;

/// <summary>
/// La orden de electrónicos que se recogen (025). <c>PickupPointId</c>, <c>Date</c> («2026-03-11») y <c>Start</c> («10:00», hora de Santo Domingo)
/// salen de <c>GET /v1/pickup-points/{id}/hours</c>. <c>PaymentMethod</c> es Cash (al recoger) o Transfer. Nunca lleva dirección ni precios:
/// los precios y el total los pone el servidor.
/// </summary>
public sealed record CreateStoreOrderRequest(
    Guid? PickupPointId, string? Date, string? Start, string? Name, string? Phone, string? Email, string? PaymentMethod, bool AcceptedTerms, CartLineDto[]? Items);

/// <summary>El vendedor cambia el punto o la hora de recogida de una orden pendiente (mismos campos que al ordenar).</summary>
public sealed record ChangePickupRequest(Guid? PickupPointId, string? Date, string? Start);

/// <summary>El equipo cancela una orden de tienda pendiente; el motivo es opcional (hasta 300 letras) y queda en el historial.</summary>
public sealed record CancelOrderRequest(string? Reason);

/// <summary>Una cuenta donde transferir: solo lo que el cliente necesita. Nunca el identificador ni si está activa.</summary>
public sealed record TransferAccountDto(string Bank, string Holder, string Number);

/// <summary>TIE-02: las cuentas activas del negocio para pagar por transferencia.</summary>
public sealed record TransferAccountsDto(IReadOnlyList<TransferAccountDto> Accounts);

/// <summary>Dónde y cuándo se recoge, tal como lo ve el cliente: la hora es la de Santo Domingo.</summary>
public sealed record StorePickupDto(Guid PointId, string PointName, string PointAddress, string Date, string Start, string End);

/// <summary>
/// Lo que recibe el cliente al ordenar. <c>Status</c> nace Pending (esperando la recogida). <c>TransferAccounts</c> viene solo con
/// transferencia. <c>ReleaseAt</c> es el momento en que se libera si no se recoge (48 horas después de la hora de recogida).
/// </summary>
public sealed record StoreOrderCreatedDto(
    Guid Id, string Number, string Status, string TrackingCode, decimal Total, string PaymentMethod, StorePickupDto Pickup,
    IReadOnlyList<OrderLineDto> Lines, TransferAccountsDto? TransferAccounts, DateTime ReleaseAt);

/// <summary>La recogida de una orden de tienda en el panel: con el momento en que se libera.</summary>
public sealed record PanelPickupDto(Guid PointId, string PointName, string PointAddress, string Date, string Start, string End, DateTime ReleaseAt);

/// <summary>Lo que ve el cliente en su seguimiento: el punto y la hora, sin datos internos.</summary>
public sealed record TrackingPickupDto(string PointName, string PointAddress, string Date, string Start, string End);

public interface IStoreCart
{
    /// <summary>
    /// Revisa el carrito contra el catálogo público de electrónicos: solo productos activos del área de electrónicos (nunca equipos
    /// de intercomunicación ni repuestos), de 1 a 10 unidades cada uno y hasta 20 distintos. No mira la existencia.
    /// </summary>
    Task<IReadOnlyList<CartLine>> ResolveAsync(CartLineDto[]? items, CancellationToken cancellationToken);
}

public interface IStoreOrderService
{
    /// <summary>TIE-02, TIE-05: crea la orden con su cliente, sus líneas, la recogida confirmada y la existencia ya descontada. Todo o nada.</summary>
    Task<StoreOrderCreatedDto> CreateAsync(CreateStoreOrderRequest request, Flt.Domain.Orders.OrderChannel channel, CancellationToken cancellationToken, Guid? draftId = null);

    /// <summary>TIE-02: las cuentas activas donde transferir (banco, titular y número).</summary>
    Task<TransferAccountsDto> ListTransferAccountsAsync(CancellationToken cancellationToken);

    /// <summary>TIE-07: cancela las órdenes pendientes cuya hora de recogida pasó hace 48 horas o más, devuelve su existencia, libera su recogida y avisa al cliente. Devuelve cuántas.</summary>
    Task<int> ReleaseDueAsync(CancellationToken cancellationToken);
}
