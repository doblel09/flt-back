namespace Flt.Domain.Visits;

/// <summary>Cómo quedó una consulta de visita.</summary>
public enum VisitQuoteStatus
{
    /// <summary>Dentro de la cobertura: hay cobro y se pueden ofrecer horas.</summary>
    Covered,

    /// <summary>Más lejos que la cobertura: se ofrece WhatsApp, sin cita ni cobro.</summary>
    OutOfZone,

    /// <summary>No se pudo medir (el servicio de rutas falló o no hay punto de partida): sin cita ni cobro.</summary>
    Unavailable,
}

/// <summary>El cobro de una visita de evaluación (TAR-03, TAR-04): tarifa base más kilómetros por la tarifa por kilómetro.</summary>
public sealed record VisitQuote(VisitQuoteStatus Status, decimal DistanceKm, decimal BaseFee, decimal DistanceFee, decimal Total)
{
    /// <summary>La distancia por carretera, redondeada a un decimal (mitad hacia arriba).</summary>
    public static decimal RoundKm(decimal meters) => Math.Round(meters / 1000m, 1, MidpointRounding.AwayFromZero);

    /// <summary>El total, redondeado al peso (mitad hacia arriba).</summary>
    public static decimal RoundToPeso(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Calcula el cobro. Se compara la distancia ya redondeada: 15.0 km entra y 15.1 km no.
    /// Fuera de la cobertura no hay cobro, solo la distancia.
    /// </summary>
    public static VisitQuote Calculate(decimal distanceMeters, decimal baseFee, decimal perKmFee, int coverageKm)
    {
        var km = RoundKm(distanceMeters);
        if (km > coverageKm) return new VisitQuote(VisitQuoteStatus.OutOfZone, km, 0, 0, 0);

        var distanceFee = km * perKmFee;
        return new VisitQuote(VisitQuoteStatus.Covered, km, baseFee, distanceFee, RoundToPeso(baseFee + distanceFee));
    }

    public static VisitQuote NotAvailable() => new(VisitQuoteStatus.Unavailable, 0, 0, 0, 0);
}
