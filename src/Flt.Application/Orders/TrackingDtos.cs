namespace Flt.Application.Orders;

/// <summary>La cita de la orden tal como la ve el cliente. La hora va en la de Santo Domingo.</summary>
/// <summary>
/// <c>Status</c>: Pending, Approved, Rejected, Cancelled, Proposed (otra hora, esperando al cliente) o Expired (la propuesta venció).
/// En una propuesta, <c>Date</c> y <c>Start</c> son la hora nueva y <c>RequestedDate</c>/<c>RequestedStart</c> la que se pidió.
/// </summary>
public sealed record TrackingAppointmentDto(
    string Date, string Start, string End, string Status, DateTime? ExpiresAt = null, string? RequestedDate = null, string? RequestedStart = null);

/// <summary>
/// Lo que ve el cliente al abrir su enlace (SEG-01). Solo lo suyo y lo que ya sabe: nunca notas internas, ni el punto del mapa,
/// ni el celular o el correo. En una orden de tienda (<c>Type</c> Store) no hay <c>Appointment</c>: <c>Pickup</c> trae el punto y la hora de recogida,
/// <c>Address</c> y <c>City</c> vienen vacías y, si se paga por transferencia, <c>TransferAccounts</c> trae las cuentas activas.
/// </summary>
public sealed record TrackingDto(
    string Number, string Status, string Service, string Brand, string Address, string City, decimal? Total, string PaymentMethod,
    DateTime CreatedAt, TrackingAppointmentDto? Appointment, bool CanCancel, string? WhatsApp,
    string Type = "Repair", IReadOnlyList<OrderLineDto>? Lines = null, decimal? DistanceKm = null, decimal? DistanceFee = null,
    TrackingPickupDto? Pickup = null, TransferAccountsDto? TransferAccounts = null, TrackingProofDto? Proof = null);
