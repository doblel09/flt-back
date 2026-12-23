using Flt.Application.Agenda;

namespace Flt.Application.Orders;

/// <summary>Una fila de la lista de órdenes del panel (diseño panel-ordenes).</summary>
public sealed record OrderListItemDto(
    Guid Id, string Number, string Customer, string Type, string Status, decimal? Total, string? AppointmentStart, string? AppointmentStatus);

public sealed record PanelCustomerDto(string Name, string Phone, string Email);

public sealed record PanelAppointmentDto(
    Guid Id, string Date, string Start, string End, string Status, string? Reason, DateTime? ProposalExpiresAt, string? RequestedDate, string? RequestedStart);

public sealed record NoteDto(Guid Id, string Text, string Author, DateTime CreatedAt);

public sealed record PaymentDto(Guid Id, decimal Amount, string Method, DateTime CreatedAt);

/// <summary>
/// El detalle de la orden para el equipo (diseño panel-orden-detalle). Aquí sí van las notas internas y los datos del cliente.
/// <c>Type</c> es Repair o Equipment; en una compra de equipos <c>Lines</c> trae los equipos con el precio del momento, <c>BaseFee</c> es 0 y
/// <c>Total</c> = líneas + <c>DistanceFee</c>.
/// </summary>
public sealed record OrderDetailDto(
    Guid Id, string Number, string Status, string Service, string Brand, string? Model, IReadOnlyList<string> Symptoms, string? Description, string PropertyType,
    PanelCustomerDto Customer, string Address, string City, string? Reference, double Latitude, double Longitude,
    decimal? DistanceKm, decimal? BaseFee, decimal? DistanceFee, decimal? Total, string PaymentMethod,
    PanelAppointmentDto? Appointment, IReadOnlyList<string> PhotoUrls, IReadOnlyList<NoteDto> Notes, IReadOnlyList<PaymentDto> Payments, DateTime CreatedAt, DateTime? DataErasedAt = null,
    string Type = "Repair", IReadOnlyList<OrderLineDto>? Lines = null);

public sealed record RejectAppointmentRequest(string? Reason);

public sealed record ProposeAppointmentRequest(string? Date, string? Start);

public sealed record AddNoteRequest(string? Text);

public sealed record EvaluateVisitRequest(string? Note);

public sealed record RegisterPaymentRequest(decimal? Amount, string? Method);

/// <summary>La respuesta del cliente a la hora propuesta.</summary>
public sealed record ProposalResponseRequest(bool? Accept);

/// <summary>SEG-07: el administrador confirma que verificó la identidad de la persona antes de borrar sus datos.</summary>
public sealed record EraseCustomerDataRequest(bool? IdentityConfirmed);

/// <summary>Lo que devuelve el borrado: cuántas órdenes se borraron ahora y cuándo se borró la orden. Sin datos personales.</summary>
public sealed record DataErasedDto(int OrdersErased, DateTime ErasedAt);
