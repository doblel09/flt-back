using System.ComponentModel.DataAnnotations;

namespace Flt.Application.Availability;

/// <summary>Un bloque de horas, en 24 horas: «08:00» a «12:00».</summary>
public sealed record TimeBlockDto(string? Start, string? End);

public sealed record AvailabilityDayDto(string Date, IReadOnlyList<TimeBlockDto> Blocks);

/// <summary>El calendario de 14 días de un área, de hoy a hoy + 13, con la fecha de Santo Domingo.</summary>
public sealed record AvailabilityDto(string From, string To, IReadOnlyList<AvailabilityDayDto> Days);

/// <summary>Publica un día: reemplaza todos sus bloques. Sin bloques, el día queda cerrado.</summary>
public sealed record SetDayRequest([Required] string? Date, IReadOnlyList<TimeBlockDto>? Blocks);

/// <summary>Aplica los mismos bloques a los días de la semana elegidos entre dos fechas (0 domingo … 6 sábado).</summary>
public sealed record ApplyRangeRequest(
    [Required] string? From, [Required] string? To, IReadOnlyList<int>? Weekdays, IReadOnlyList<TimeBlockDto>? Blocks, bool? ConfirmReplace);

public sealed record RangeResultDto(int DaysChanged, AvailabilityDto Availability);
