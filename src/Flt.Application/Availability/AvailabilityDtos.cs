using System.ComponentModel.DataAnnotations;

namespace Flt.Application.Availability;

/// <summary>Un bloque de horas, en 24 horas: «08:00» a «12:00».</summary>
public sealed record TimeBlockDto(string? Start, string? End);

public sealed record AvailabilityDayDto(string Date, IReadOnlyList<TimeBlockDto> Blocks);

/// <summary>El calendario de 14 días de un área, de hoy a hoy + 13, con la fecha de Santo Domingo.</summary>
/// <summary>
/// <c>KeptAppointments</c>: al publicar, las citas activas que quedaron fuera de las horas nuevas. Se conservan y se avisan (DIS-05);
/// en una consulta simple va vacía.
/// </summary>
public sealed record AvailabilityDto(string From, string To, IReadOnlyList<AvailabilityDayDto> Days, IReadOnlyList<KeptAppointmentDto> KeptAppointments);

public sealed record KeptAppointmentDto(Guid Id, string Date, string Start, string End, string Status);

/// <summary>Publica un día: reemplaza todos sus bloques. Sin bloques, el día queda cerrado.</summary>
public sealed record SetDayRequest([Required] string? Date, IReadOnlyList<TimeBlockDto>? Blocks);

/// <summary>
/// Aplica los mismos bloques a las fechas elegidas. Dos formas, que no se mezclan: <c>Dates</c> (DIS-06, fechas sueltas «yyyy-MM-dd»)
/// o <c>From</c>, <c>To</c> y <c>Weekdays</c> (los días de la semana elegidos entre dos fechas; 0 domingo … 6 sábado).
/// </summary>
public sealed record ApplyRangeRequest(
    string? From, string? To, IReadOnlyList<int>? Weekdays, IReadOnlyList<TimeBlockDto>? Blocks, bool? ConfirmReplace, IReadOnlyList<string>? Dates = null);

public sealed record RangeResultDto(int DaysChanged, AvailabilityDto Availability);
