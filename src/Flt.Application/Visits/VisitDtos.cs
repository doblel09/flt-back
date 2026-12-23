using System.ComponentModel.DataAnnotations;

namespace Flt.Application.Visits;

/// <summary>El punto de la puerta del cliente, el que marca en el mapa.</summary>
public sealed record QuoteVisitRequest([Required] double? Latitude, [Required] double? Longitude);

/// <summary>
/// El cobro de la visita. <c>Status</c> es Covered, OutOfZone o Unavailable. Los montos van en pesos dominicanos;
/// fuera de la cobertura o sin medir son 0. <c>WhatsApp</c> solo viene fuera de la cobertura y si el negocio lo escribió.
/// Nunca trae el punto de partida del técnico.
/// </summary>
public sealed record VisitQuoteDto(string Status, decimal DistanceKm, decimal BaseFee, decimal DistanceFee, decimal Total, int CoverageKm, string? WhatsApp);
