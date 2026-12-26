namespace Flt.Application.Catalog;

/// <summary>
/// Los filtros del catálogo público. Lo que no se manda no filtra. <c>Area</c> es Intercom (por omisión) o Electronics; <c>Category</c> y
/// <c>Usage</c> aceptan varios valores separados por coma; <c>PropertyType</c> es solo de intercomunicación.
/// </summary>
public sealed record ProductSearch(
    string? Category, Guid? BrandId, decimal? MinPrice, decimal? MaxPrice, string? PropertyType, string? Query, string? Area = null, string? Usage = null);

/// <summary>Una tarjeta del catálogo. Nunca trae la existencia exacta.</summary>
public sealed record ProductSummaryDto(
    Guid Id, string Name, string? Model, string? Category, string? CategoryName, Guid? BrandId, string? BrandName, decimal Price,
    bool InstallationIncluded, bool Available, IReadOnlyList<string> PropertyTypes, string? ImageUrl, string? Usage = null, string? Description = null, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ApartmentCapacity = null);

public sealed record ProductImageDto(Guid Id, string Url);

/// <summary>La página de un equipo o electrónico. La garantía sale de la de su tipo (equipos nuevos o electrónicos); si no está configurada va vacía. <c>Condition</c> solo en usados.</summary>
public sealed record ProductDetailDto(
    Guid Id, string Name, string? Model, string? Category, string? CategoryName, Guid? BrandId, string? BrandName, decimal Price,
    bool InstallationIncluded, int InstallMinutes, bool Available, IReadOnlyList<string> PropertyTypes, string? Description, string? Includes,
    string? Warranty, IReadOnlyList<ProductImageDto> Images, string? Usage = null, string? Condition = null,
    string? WarrantyLabel = null, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ApartmentCapacity = null);

/// <summary>Lo que ve el panel: todo, con la existencia exacta y el estado.</summary>
public sealed record ProductAdminDto(
    Guid Id, string Area, string Name, string? Model, string? Category, string? CategoryName, Guid? BrandId, string? BrandName, decimal Price,
    int Stock, int InstallMinutes, bool IsActive, string? Description, string? Includes, IReadOnlyList<string> PropertyTypes,
    string? Usage, string? Condition, IReadOnlyList<ProductImageDto> Photos, int? ApartmentCapacity = null);

/// <summary>Crear o editar. Los números llevan «?» para que, si faltan, se marque el campo y no se tome un 0.</summary>
public sealed record SaveProductRequest(
    string? Area, string? Name, string? Model, string? Category, Guid? BrandId, decimal? Price, int? Stock, int? InstallMinutes, bool? IsActive,
    string? Description, string? Includes, IReadOnlyList<string>? PropertyTypes, string? Usage, string? Condition, IReadOnlyList<Guid>? PhotoIds, string? BrandName = null, int? ApartmentCapacity = null);
