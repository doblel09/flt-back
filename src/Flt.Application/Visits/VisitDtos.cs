using System.ComponentModel.DataAnnotations;

namespace Flt.Application.Visits;

/// <summary>El punto de la puerta del cliente, el que marca en el mapa.</summary>
/// <remarks><c>Purpose</c> es opcional: con <c>Equipment</c> (EQU-06 de 021, la instalación no cobra distancia) el servidor devuelve la distancia y la cobertura pero los montos en 0. Vacío o <c>Repair</c> cobra como siempre.</remarks>
public sealed record QuoteVisitRequest([Required] double? Latitude, [Required] double? Longitude, string? Purpose = null)
{
    public const string EquipmentPurpose = "Equipment";

    public bool IsForEquipment => string.Equals(Purpose?.Trim(), EquipmentPurpose, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// El cobro de la visita. <c>Status</c> es Covered, OutOfZone o Unavailable. Los montos van en pesos dominicanos;
/// fuera de la cobertura o sin medir son 0. <c>WhatsApp</c> solo viene fuera de la cobertura y si el negocio lo escribió.
/// Nunca trae el punto de partida del técnico.
/// <c>Reason</c> es null o <c>LimitReached</c> (TAR-09): el visitante ya calculó el máximo de puntos distintos; entonces el estado es
/// Unavailable y <c>Limit</c> trae el tope alcanzado (2 por sesión o 4 por IP) para decir «N de N».
/// </summary>
public sealed record VisitQuoteDto(string Status, decimal DistanceKm, decimal BaseFee, decimal DistanceFee, decimal Total, int CoverageKm, string? WhatsApp,
    string? Reason = null, int? Limit = null)
{
    public const string LimitReached = "LimitReached";
}
