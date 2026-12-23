namespace Flt.Application.Orders;

/// <summary>La cita de la orden tal como la ve el cliente. La hora va en la de Santo Domingo.</summary>
public sealed record TrackingAppointmentDto(string Date, string Start, string End, string Status);

/// <summary>
/// Lo que ve el cliente al abrir su enlace (SEG-01). Solo lo suyo y lo que ya sabe: nunca notas internas, ni el punto del mapa,
/// ni el celular o el correo.
/// </summary>
public sealed record TrackingDto(
    string Number, string Status, string Service, string Brand, string Address, string City, decimal? Total, string PaymentMethod,
    DateTime CreatedAt, TrackingAppointmentDto? Appointment);
