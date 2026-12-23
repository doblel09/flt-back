namespace Flt.Domain.Pickup;

/// <summary>
/// Un lugar donde el cliente recoge lo que compró en electrónicos (TIE-01). Quitarlo lo desactiva: las órdenes que lo usan lo conservan.
/// La dirección es pública (el cliente debe saber dónde recoger); no es la del negocio ni el punto de partida del técnico.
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

    /// <summary>Los campos que no valen (name, address, hourlyCapacity). Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> Validate(string? name, string? address, int? hourlyCapacity)
    {
        var invalid = new List<string>();
        if (!Fits(name, MaxNameLength)) invalid.Add("name");
        if (!Fits(address, MaxAddressLength)) invalid.Add("address");
        if (hourlyCapacity is null or < 1) invalid.Add("hourlyCapacity");
        return invalid;
    }

    private static bool Fits(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max;

    public static PickupPoint Create(string name, string address, int hourlyCapacity)
    {
        EnsureValid(name, address, hourlyCapacity);
        return new PickupPoint { Id = Guid.NewGuid(), Name = name.Trim(), Address = address.Trim(), HourlyCapacity = hourlyCapacity, IsActive = true };
    }

    public void Update(string name, string address, int hourlyCapacity, bool isActive)
    {
        EnsureValid(name, address, hourlyCapacity);
        Name = name.Trim();
        Address = address.Trim();
        HourlyCapacity = hourlyCapacity;
        IsActive = isActive;
    }

    private static void EnsureValid(string? name, string? address, int? hourlyCapacity)
    {
        var invalid = Validate(name, address, hourlyCapacity);
        if (invalid.Count > 0)
            throw new ArgumentException("Estos campos no valen: " + string.Join(", ", invalid) + ".");
    }
}
