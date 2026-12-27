namespace Flt.Domain.Pickup;

/// <summary>
/// Un lugar donde el cliente recoge lo que compró en electrónicos (TIE-01). Quitarlo lo desactiva: las órdenes que lo usan lo conservan.
/// La dirección y la ubicación en el mapa son públicas (el cliente debe saber dónde recoger); no son las del negocio ni el punto de partida del técnico.
/// </summary>
public sealed class PickupPoint
{
    public const int MaxNameLength = 80;
    public const int MaxAddressLength = 200;

    // Para EF Core.
    private PickupPoint() { }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public string Address { get; private set; } = "";

    /// <summary>Cuántas recogidas caben en una misma hora.</summary>
    public int HourlyCapacity { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>TIE-08: dónde está el punto en el mapa. Vacías solo en los puntos anteriores al cambio, hasta que se completen.</summary>
    public double? Latitude { get; private set; }

    public double? Longitude { get; private set; }

    /// <summary>Los campos que no valen (name, address, hourlyCapacity, latitude, longitude). Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> Validate(string? name, string? address, int? hourlyCapacity, double? latitude, double? longitude)
    {
        var invalid = new List<string>();
        if (!Fits(name, MaxNameLength)) invalid.Add("name");
        if (!Fits(address, MaxAddressLength)) invalid.Add("address");
        if (hourlyCapacity is null or < 1) invalid.Add("hourlyCapacity");

        // La ubicación es obligatoria: la latitud y la longitud, las dos y dentro de su rango.
        if (!InRange(latitude, 90)) invalid.Add("latitude");
        if (!InRange(longitude, 180)) invalid.Add("longitude");
        return invalid;
    }

    private static bool InRange(double? value, double limit) => value is { } v && double.IsFinite(v) && Math.Abs(v) <= limit;

    private static bool Fits(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max;

    public static PickupPoint Create(string name, string address, int hourlyCapacity, double latitude, double longitude)
    {
        EnsureValid(name, address, hourlyCapacity, latitude, longitude);
        return new PickupPoint { Id = Guid.NewGuid(), Name = name.Trim(), Address = address.Trim(), HourlyCapacity = hourlyCapacity, IsActive = true, Latitude = latitude, Longitude = longitude };
    }

    public void Update(string name, string address, int hourlyCapacity, bool isActive, double latitude, double longitude)
    {
        EnsureValid(name, address, hourlyCapacity, latitude, longitude);
        Name = name.Trim();
        Address = address.Trim();
        HourlyCapacity = hourlyCapacity;
        IsActive = isActive;
        Latitude = latitude;
        Longitude = longitude;
    }

    private static void EnsureValid(string? name, string? address, int? hourlyCapacity, double? latitude, double? longitude)
    {
        var invalid = Validate(name, address, hourlyCapacity, latitude, longitude);
        if (invalid.Count > 0)
            throw new ArgumentException("Estos campos no valen: " + string.Join(", ", invalid) + ".");
    }
}
