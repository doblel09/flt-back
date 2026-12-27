using Flt.Domain.Orders;

namespace Flt.Domain.Catalog;

/// <summary>Categorías del catálogo de intercomunicación (el diseño las lista así). Las de electrónicos (Mobile, Laptop, Console, Accessory) son del 023 y tampoco se mezclan con las de intercomunicación. <c>SparePart</c> (020) solo se factura en reparaciones: el catálogo público nunca la muestra.</summary>
public enum ProductCategory { VideoIntercom, AudioIntercom, AccessControl, SparePart, Mobile, Laptop, Console, Accessory }

/// <summary>Solo electrónicos (023): nuevo o usado.</summary>
public enum ProductUsage { New, Used }

/// <summary>Un dato del producto que no vale, o que el área no admite.</summary>
public sealed record ProductInput(
    Area? Area, string? Name, string? Model, ProductCategory? Category, Guid? BrandId, decimal? Price, int? Stock, int? InstallMinutes,
    bool? IsActive, string? Description, string? Includes, IReadOnlyList<PropertyType> PropertyTypes, ProductUsage? Usage, string? Condition, string? BrandName = null, int? ApartmentCapacity = null);

/// <summary>
/// Un producto del catálogo (EQU-01, EQU-08). Sirve a las dos áreas: los campos de electrónicos (uso y condición) existen
/// desde ahora y los usa el 023. Quitarlo es desactivarlo, nunca borrarlo: las facturas lo referencian (020).
/// Sin tipos de inmueble marcados, sirve para cualquiera.
/// </summary>
public sealed class Product
{
    public const int MaxNameLength = 120;
    public const int MaxModelLength = 60;
    public const int MaxDescriptionLength = 1000;
    public const int MaxIncludesLength = 500;
    public const int MaxConditionLength = 200;
    public const int MaxBrandNameLength = 50;
    public const int MaxPhotos = 6;
    public const decimal MaxPrice = 99_999_999m;
    public const int MaxStock = 100_000;
    public const int MaxInstallMinutes = 1440;
    public const int MaxApartmentCapacity = 999;

    // Para EF Core.
    private Product() { }

    public Guid Id { get; private set; }
    public Area Area { get; private set; }
    public string Name { get; private set; } = "";
    public string? Model { get; private set; }
    public ProductCategory? Category { get; private set; }
    /// <summary>Solo intercomunicación: una marca de Ajustes.</summary>
    public Guid? BrandId { get; private set; }

    /// <summary>Solo electrónicos (TIE-10): la marca la escribe quien guarda el producto.</summary>
    public string? BrandName { get; private set; }
    public decimal Price { get; private set; }
    public int Stock { get; private set; }
    public int InstallMinutes { get; private set; }
    public bool IsActive { get; private set; }
    public string? Description { get; private set; }
    public string? Includes { get; private set; }

    /// <summary>Los tipos de inmueble separados por coma (como los síntomas de una reparación).</summary>
    public string PropertyTypesText { get; private set; } = "";

    /// <summary>Solo intercomunicación (CAP-01): los apartamentos que soporta una central, de 1 a 999. Vacío = no es una central.</summary>
    public int? ApartmentCapacity { get; private set; }

    public ProductUsage? Usage { get; private set; }
    public string? Condition { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public IReadOnlyList<PropertyType> PropertyTypes
        => PropertyTypesText.Length == 0 ? [] : PropertyTypesText.Split(',').Select(Enum.Parse<PropertyType>).ToList();

    public bool IsAvailable => Stock > 0;

    /// <summary>Los campos que no valen. Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> Validate(ProductInput input)
    {
        var invalid = new List<string>();
        var name = Clean(input.Name);
        if (input.Area is null || !Enum.IsDefined(input.Area.Value)) invalid.Add("area");
        if (name is null || name.Length > MaxNameLength) invalid.Add("name");
        if (Length(input.Model) > MaxModelLength) invalid.Add("model");
        if (input.Area == Domain.Area.Intercom)
        {
            if (input.Category is null || !Enum.IsDefined(input.Category.Value) || IsElectronicsCategory(input.Category.Value)) invalid.Add("category");
            if (input.Usage is not null || !string.IsNullOrWhiteSpace(input.Condition)) invalid.Add("usage");
            if (!string.IsNullOrWhiteSpace(input.BrandName)) invalid.Add("brandName"); // la marca escrita es de electrónicos
        }
        else if (input.Area == Domain.Area.Electronics)
        {
            // Electrónicos (TIE-06): nuevo o usado; un usado describe su condición (guardado activo o no) y un nuevo no lleva.
            if (input.Category is not null && !IsElectronicsCategory(input.Category.Value)) invalid.Add("category");
            if (input.Usage is null) invalid.Add("usage");
            else if (input.Usage == ProductUsage.Used && string.IsNullOrWhiteSpace(input.Condition)) invalid.Add("condition");
            else if (input.Usage == ProductUsage.New && !string.IsNullOrWhiteSpace(input.Condition)) invalid.Add("condition");
            if (input.InstallMinutes is not null and not 0) invalid.Add("installMinutes"); // la instalación es solo de equipos
            if (input.BrandId is not null) invalid.Add("brandId"); // las marcas de Ajustes son de intercomunicación
            if (Clean(input.BrandName)?.Length > MaxBrandNameLength) invalid.Add("brandName");
        }

        if (input.Price is null or < 0 or > MaxPrice || decimal.Round(input.Price.Value, 2) != input.Price) invalid.Add("price");
        else if (input.IsActive == true && input.Price == 0) invalid.Add("price"); // no se publica sin precio
        if (input.ApartmentCapacity is not null && (input.Area != Domain.Area.Intercom || input.ApartmentCapacity is < 1 or > MaxApartmentCapacity)) invalid.Add("apartmentCapacity");
        if (input.Stock is null or < 0 or > MaxStock) invalid.Add("stock");
        if (input.InstallMinutes is null or < 0 or > MaxInstallMinutes) invalid.Add("installMinutes");
        if (input.IsActive is null) invalid.Add("isActive");
        if (Length(input.Description) > MaxDescriptionLength) invalid.Add("description");
        if (Length(input.Includes) > MaxIncludesLength) invalid.Add("includes");
        if (Length(input.Condition) > MaxConditionLength) invalid.Add("condition");
        if (input.Usage is not null && !Enum.IsDefined(input.Usage.Value)) invalid.Add("usage");
        if (input.PropertyTypes.Any(t => !Enum.IsDefined(t))) invalid.Add("propertyTypes");
        return invalid.Distinct().ToList();
    }

    public static Product Create(ProductInput input, DateTime nowUtc)
    {
        var product = new Product { Id = Guid.NewGuid(), Area = input.Area!.Value, CreatedAtUtc = nowUtc };
        product.Apply(input);
        return product;
    }

    /// <summary>Cambia los datos. El área no cambia: decide quién lo administra.</summary>
    public void Update(ProductInput input)
    {
        if (input.Area != Area) throw new ArgumentException("El área de un producto no cambia.", nameof(input));
        Apply(input);
    }

    private void Apply(ProductInput input)
    {
        var invalid = Validate(input);
        if (invalid.Count > 0) throw new ArgumentException("Estos campos no valen: " + string.Join(", ", invalid) + ".", nameof(input));
        Name = Clean(input.Name)!;
        Model = Clean(input.Model);
        Category = input.Category;
        BrandId = input.BrandId;
        BrandName = Clean(input.BrandName);
        Price = input.Price!.Value;
        Stock = input.Stock!.Value;
        InstallMinutes = input.InstallMinutes!.Value;
        IsActive = input.IsActive!.Value;
        Description = OrNull(input.Description);
        Includes = OrNull(input.Includes);
        PropertyTypesText = string.Join(',', input.PropertyTypes.Distinct().Order());
        Usage = input.Usage;
        Condition = OrNull(input.Condition);
        ApartmentCapacity = input.ApartmentCapacity;
    }

    public static string CategoryName(ProductCategory category) => category switch
    {
        ProductCategory.VideoIntercom => "Videoporteros",
        ProductCategory.AudioIntercom => "Intercoms de audio",
        ProductCategory.SparePart => "Repuestos",
        ProductCategory.Mobile => "Móviles",
        ProductCategory.Laptop => "Laptops",
        ProductCategory.Console => "Consolas",
        ProductCategory.Accessory => "Accesorios",
        _ => "Control de acceso",
    };

    /// <summary>Se muestra en el catálogo si está activo y es de intercomunicación.</summary>
    public bool IsPublicIntercom => IsActive && Area == Domain.Area.Intercom && Category != ProductCategory.SparePart;

    /// <summary>Se muestra en la tienda de electrónicos si está activo y es de ese área.</summary>
    public bool IsPublicElectronics => IsActive && Area == Domain.Area.Electronics;

    public static bool IsElectronicsCategory(ProductCategory category) => category is ProductCategory.Mobile or ProductCategory.Laptop or ProductCategory.Console or ProductCategory.Accessory;

    private static string? Clean(string? value)
    {
        var clean = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? null : clean;
    }

    private static string? OrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int Length(string? value) => value?.Trim().Length ?? 0;
}
