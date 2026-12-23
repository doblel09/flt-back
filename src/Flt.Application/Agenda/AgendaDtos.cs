using System.ComponentModel.DataAnnotations;
using Flt.Application.Availability;
using Flt.Application.Orders;

namespace Flt.Application.Agenda;

/// <summary>El punto de la puerta del cliente; con él se miden los viajes entre visitas.</summary>
/// <summary>Con <c>Items</c> (el carrito de una compra, 021) la duración es la de la instalación; sin ellos, la de la visita de evaluación.</summary>
public sealed record FindSlotsRequest([Required] double? Latitude, [Required] double? Longitude, CartLineDto[]? Items = null);

/// <summary>Una hora de inicio ofrecida: «08:00» a «09:00», en la hora de Santo Domingo.</summary>
public sealed record SlotDto(string Start, string End);

public sealed record SlotDayDto(string Date, IReadOnlyList<SlotDto> Slots);

/// <summary>Las horas de los próximos 14 días. <c>Status</c>: Covered (hay horas o no), OutOfZone o Unavailable (no se pudo medir): en los dos últimos no hay horas.</summary>
public sealed record SlotsDto(string Status, IReadOnlyList<SlotDayDto> Days);

public sealed record HoldSlotRequest([Required] double? Latitude, [Required] double? Longitude, [Required] string? Date, [Required] string? Start, Guid? ReplaceHoldId, CartLineDto[]? Items = null);

/// <summary>La hora apartada. <c>Id</c> es el secreto del cliente para liberarla o confirmarla.</summary>
public sealed record HoldDto(Guid Id, string Date, string Start, string End, DateTime ExpiresAt);

public sealed record AgendaAppointmentDto(Guid Id, string Start, string End, string Status, int? TravelAndMarginMinutes);

public sealed record AgendaDayDto(string Date, bool Closed, IReadOnlyList<TimeBlockDto> Blocks, IReadOnlyList<AgendaAppointmentDto> Appointments);

/// <summary>Una semana de la agenda de un área (de lunes a domingo).</summary>
public sealed record AgendaDto(string From, string To, IReadOnlyList<AgendaDayDto> Days);

public sealed record AppointmentDto(Guid Id, string Date, string Start, string End, string Status);
