namespace Flt.Domain.Settings;

/// <summary>
/// Punto de partida del técnico y tarifas de las visitas (TAR-01, TAR-02). Un solo registro.
/// Sin punto de partida no se ofrecen visitas. El punto nunca sale por una ruta pública (TAR-07).
/// </summary>
public sealed class ServiceRates
{
    public const decimal MaxFee = 10_000_000m;
    public const int DefaultCoverageKm = 15;
    public const int MaxCoverageKm = 500;
    public const int DefaultBufferMinutes = 15;
    public const int MaxBufferMinutes = 240;

    // Para EF Core.
    private ServiceRates() { }

    public Guid Id { get; private set; }
    public decimal BaseFee { get; private set; }
    public decimal PerKmFee { get; private set; }
    public int CoverageKm { get; private set; }
    public int BufferMinutes { get; private set; }
    public double? StartLatitude { get; private set; }
    public double? StartLongitude { get; private set; }

    public bool HasStartPoint => StartLatitude.HasValue && StartLongitude.HasValue;

    /// <summary>Tarifas en cero (el negocio aún no las define), 15 km de cobertura y 15 minutos de margen, sin punto de partida.</summary>
    public static ServiceRates CreateDefault()
        => new() { Id = Guid.NewGuid(), CoverageKm = DefaultCoverageKm, BufferMinutes = DefaultBufferMinutes };

    /// <summary>Los campos que no valen, con los nombres que usa la API (camelCase). Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> Validate(decimal baseFee, decimal perKmFee, int coverageKm, int bufferMinutes, double? latitude, double? longitude)
    {
        var invalid = new List<string>();
        if (!IsValidFee(baseFee)) invalid.Add("baseFee");
        if (!IsValidFee(perKmFee)) invalid.Add("perKmFee");
        if (coverageKm is < 1 or > MaxCoverageKm) invalid.Add("coverageKm");
        if (bufferMinutes is < 0 or > MaxBufferMinutes) invalid.Add("bufferMinutes");

        // Las dos coordenadas o ninguna: un punto a medias no sirve para calcular distancias.
        if (latitude.HasValue != longitude.HasValue)
            invalid.Add(latitude.HasValue ? "startLongitude" : "startLatitude");
        else if (latitude.HasValue)
        {
            if (!IsFinite(latitude.Value) || latitude.Value is < -90 or > 90) invalid.Add("startLatitude");
            if (!IsFinite(longitude!.Value) || longitude.Value is < -180 or > 180) invalid.Add("startLongitude");
        }

        return invalid;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    // Cero o más, con centavos como máximo, y un tope para que un error de dedo no llegue a la base.
    private static bool IsValidFee(decimal fee) => fee is >= 0 and <= MaxFee && decimal.Round(fee, 2) == fee;

    public void Update(decimal baseFee, decimal perKmFee, int coverageKm, int bufferMinutes, double? latitude, double? longitude)
    {
        var invalid = Validate(baseFee, perKmFee, coverageKm, bufferMinutes, latitude, longitude);
        if (invalid.Count > 0)
            throw new ArgumentException("Estos campos no valen: " + string.Join(", ", invalid) + ".");

        BaseFee = baseFee;
        PerKmFee = perKmFee;
        CoverageKm = coverageKm;
        BufferMinutes = bufferMinutes;
        StartLatitude = latitude;
        StartLongitude = longitude;
    }
}
