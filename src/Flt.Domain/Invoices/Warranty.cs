namespace Flt.Domain.Invoices;

/// <summary>
/// La garantía de un tipo de factura (GAR-01). Una por tipo. Nace vacía: el negocio aún no define duración, cobertura ni exclusiones,
/// y nada se inventa. Sin días configurados no se propone. Al emitir se congela su texto (GAR-02).
/// </summary>
public sealed class Warranty
{
    public const int MaxDays = 3650;
    public const int MaxTextLength = 1000;

    /// <summary>Lo que dice una factura vendida sin garantía.</summary>
    public const string NoWarrantyText = "Se vende sin garantía.";

    // Para EF Core.
    private Warranty() { }

    public Guid Id { get; private set; }
    public InvoiceType Type { get; private set; }

    /// <summary>Días de garantía (en electrónicos, la de los nuevos). Vacío = sin configurar.</summary>
    public int? Days { get; private set; }

    /// <summary>Solo electrónicos: días de garantía de los usados.</summary>
    public int? UsedDays { get; private set; }
    public string? Coverage { get; private set; }
    public string? Exclusions { get; private set; }

    public bool IsConfigured => Days > 0 && (Type != InvoiceType.Electronics || UsedDays > 0);

    public string Title => TitleOf(Type);

    public static string TitleOf(InvoiceType type) => type switch
    {
        InvoiceType.Repair => "Garantía de reparación",
        InvoiceType.NewEquipment => "Garantía de equipos nuevos",
        _ => "Garantía de electrónicos",
    };

    public static Warranty CreateEmpty(InvoiceType type) => new() { Id = Guid.NewGuid(), Type = type };

    /// <summary>Los campos que no valen (days, usedDays, coverage, exclusions). Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> Validate(InvoiceType type, int? days, int? usedDays, string? coverage, string? exclusions)
    {
        var invalid = new List<string>();
        if (days is < 0 or > MaxDays) invalid.Add("days");
        if (usedDays is < 0 or > MaxDays || (usedDays > 0 && type != InvoiceType.Electronics)) invalid.Add("usedDays");
        if ((coverage?.Trim().Length ?? 0) > MaxTextLength) invalid.Add("coverage");
        if ((exclusions?.Trim().Length ?? 0) > MaxTextLength) invalid.Add("exclusions");
        return invalid;
    }

    private static string? OrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public void Update(int? days, int? usedDays, string? coverage, string? exclusions)
    {
        var invalid = Validate(Type, days, usedDays, coverage, exclusions);
        if (invalid.Count > 0) throw new ArgumentException("Estos campos no valen: " + string.Join(", ", invalid) + ".");
        Days = days > 0 ? days : null;
        UsedDays = usedDays > 0 ? usedDays : null;
        Coverage = OrNull(coverage);
        Exclusions = OrNull(exclusions);
    }

    /// <summary>El texto que se congela en la factura emitida ese día (hora de Santo Domingo).</summary>
    public string BuildText(DateOnly issuedOn)
    {
        if (!IsConfigured) throw new InvalidOperationException("La garantía no está configurada.");
        var parts = new List<string>();
        if (Type == InvoiceType.Electronics)
            parts.Add($"Equipos nuevos: {DaysText(Days!.Value)}. Equipos usados: {DaysText(UsedDays!.Value)}.");
        else
            parts.Add($"Válida hasta el {SpanishDate(issuedOn.AddDays(Days!.Value))}.");
        if (Coverage is not null) parts.Add($"Cubre {Coverage.TrimEnd('.')}.");
        if (Exclusions is not null) parts.Add($"No cubre {Exclusions.TrimEnd('.')}.");
        return string.Join(' ', parts);
    }

    /// <summary>El texto del catálogo (sin fecha de factura): «90 días de garantía. Cubre … No cubre …». Vacío si no está configurada.</summary>
    public string? BuildCatalogText(bool used = false)
    {
        var days = used ? UsedDays : Days;
        var parts = new List<string>();
        if (days is > 0) parts.Add($"{DaysText(days.Value)} de garantía.");
        else if (!used) return null;
        if (Coverage is not null) parts.Add($"Cubre {Coverage.TrimEnd('.')}.");
        if (Exclusions is not null) parts.Add($"No cubre {Exclusions.TrimEnd('.')}.");
        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    /// <summary>«Condiciones» para un usado sin días (no se habla de garantía); «Garantía» en los demás casos.</summary>
    public string CatalogLabel(bool used = false) => used && UsedDays is not > 0 ? "Condiciones" : "Garantía";

    private static string DaysText(int days) => days == 1 ? "1 día" : $"{days} días";

    private static string SpanishDate(DateOnly date)
    {
        string[] months = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
        return $"{date.Day} de {months[date.Month - 1]} de {date.Year}";
    }
}
