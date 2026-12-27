using Flt.Application.Agenda;

namespace Flt.Application.Orders;

/// <summary>
/// La solicitud de reparación (REP-01). <c>BrandId</c> vacío significa «Otra»: entonces <c>OtherBrand</c> es obligatoria (REP-06).
/// <c>HoldId</c> es la hora que el cliente apartó en el paso 3; sin ella no se crea la cita.
/// </summary>
public sealed record CreateRepairRequest(
    Guid? BrandId, string? OtherBrand, string? Model, string[]? Symptoms, string? Description, string? PropertyType,
    string? Address, string? City, string? Reference, double? Latitude, double? Longitude, Guid? HoldId,
    string? Name, string? Phone, string? Email, string? PaymentMethod, bool AcceptedTerms, Guid[]? PhotoIds, int? ApartmentCount = null);

/// <summary>
/// Lo que recibe el cliente. <c>Appointment</c> viene vacía si no se pudo medir la distancia (TAR-06): la orden queda sin cita ni cobro
/// y el negocio la coordina. <c>Total</c> es lo que se paga después de recibir la visita.
/// </summary>
public sealed record OrderCreatedDto(Guid Id, string Number, string Status, string TrackingCode, decimal? Total, AppointmentDto? Appointment);
