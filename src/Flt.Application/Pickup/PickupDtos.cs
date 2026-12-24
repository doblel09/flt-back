using System.ComponentModel.DataAnnotations;

namespace Flt.Application.Pickup;

/// <summary>Un punto de recogida en el panel: con su cupo y si está activo.</summary>
public sealed record PickupPointDto(Guid Id, string Name, string Address, int HourlyCapacity, bool IsActive, double? Latitude, double? Longitude);

/// <summary>Un punto que el cliente puede elegir: solo lo que necesita para saber dónde recoger.</summary>
public sealed record PublicPickupPointDto(Guid Id, string Name, string Address, double? Latitude, double? Longitude);

/// <summary>Crea o cambia un punto. <c>IsActive</c> vacío: al crear queda activo, al cambiar no se toca.</summary>
public sealed record SavePickupPointRequest(string? Name, string? Address, int? HourlyCapacity, bool? IsActive, double? Latitude, double? Longitude);

/// <summary>Una hora de recogida con cupo libre: «10:00» a «11:00», de Santo Domingo.</summary>
public sealed record PickupSlotDto(string Start, string End);

public sealed record PickupDayDto(string Date, IReadOnlyList<PickupSlotDto> Slots);

/// <summary>Las horas con cupo de un punto en los próximos 14 días (hoy y los 13 siguientes), con un día por entrada.</summary>
public sealed record PickupHoursDto(Guid PointId, IReadOnlyList<PickupDayDto> Days);
