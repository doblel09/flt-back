namespace Flt.Domain.Settings;

/// <summary>Datos del negocio. Un solo registro. La dirección aparece únicamente en la factura (TAR-07).</summary>
public sealed class BusinessProfile
{
    public const int MaxNameLength = 120;
    public const int MaxEmailLength = 320;
    public const int MaxPhoneLength = 30;
    public const int MaxAddressLength = 300;

    // Para EF Core.
    private BusinessProfile() { }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public string? WhatsApp { get; private set; }
    public string? InvoiceAddress { get; private set; }

    /// <summary>Solo el nombre. Lo demás lo escribe el administrador: nada se inventa.</summary>
    public static BusinessProfile CreateDefault() => new() { Id = Guid.NewGuid(), Name = "FLT Technologies" };

    /// <summary>Los campos que no valen (name, email, phone, whatsApp, invoiceAddress). Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> Validate(string? name, string? email, string? phone, string? whatsApp, string? invoiceAddress)
    {
        var invalid = new List<string>();
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength) invalid.Add("name");
        if (!IsOptionalEmail(email)) invalid.Add("email");
        if (Length(phone) > MaxPhoneLength) invalid.Add("phone");
        if (Length(whatsApp) > MaxPhoneLength) invalid.Add("whatsApp");
        if (Length(invoiceAddress) > MaxAddressLength) invalid.Add("invoiceAddress");
        return invalid;
    }

    private static int Length(string? value) => value?.Trim().Length ?? 0;

    private static bool IsOptionalEmail(string? email)
    {
        var text = email?.Trim();
        if (string.IsNullOrEmpty(text)) return true;
        if (text.Length > MaxEmailLength || text.Any(char.IsWhiteSpace)) return false;

        var at = text.IndexOf('@');
        return at > 0 && at == text.LastIndexOf('@') && at < text.Length - 1;
    }

    private static string? OrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public void Update(string name, string? email, string? phone, string? whatsApp, string? invoiceAddress)
    {
        var invalid = Validate(name, email, phone, whatsApp, invoiceAddress);
        if (invalid.Count > 0)
            throw new ArgumentException("Estos campos no valen: " + string.Join(", ", invalid) + ".");

        Name = name.Trim();
        Email = OrNull(email);
        Phone = OrNull(phone);
        WhatsApp = OrNull(whatsApp);
        InvoiceAddress = OrNull(invoiceAddress);
    }
}
