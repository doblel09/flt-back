using Flt.Application.Files;
using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Files;
using Flt.Domain.Settings;

namespace Flt.Application.Catalog;

/// <summary>Arma las URL temporales de las fotos y los DTO. Las fotos de un producto no tienen secreto, pero sus enlaces vencen igual (ARC-02).</summary>
internal sealed class ProductMapper(IFileStorage storage, StorageOptions options)
{
    public ProductImageDto Image(StoredFile file)
        => new(file.Id, storage.CreateReadUrl(file.Key, TimeSpan.FromSeconds(options.UrlTtlSeconds)));

    private static string? BrandName(Product p, IReadOnlyDictionary<Guid, Brand> brands)
        => p.BrandName ?? (p.BrandId is { } id && brands.TryGetValue(id, out var brand) ? brand.Name : null);

    private static string? CategoryName(Product p) => p.Category is { } c ? Product.CategoryName(c) : null;

    public ProductSummaryDto Summary(Product p, IReadOnlyDictionary<Guid, Brand> brands, StoredFile? photo)
        => new(p.Id, p.Name, p.Model, p.Category?.ToString(), CategoryName(p), p.BrandId, BrandName(p, brands), p.Price, p.Area == Area.Intercom, p.IsAvailable,
            p.PropertyTypes.Select(t => t.ToString()).ToList(), photo is null ? null : Image(photo).Url, p.Usage?.ToString(),
            p.Area == Area.Electronics ? p.Description : null, p.ApartmentCapacity);

    public ProductDetailDto Detail(Product p, IReadOnlyDictionary<Guid, Brand> brands, IEnumerable<StoredFile> photos, string? warranty, string? warrantyLabel = null)
        => new(p.Id, p.Name, p.Model, p.Category?.ToString(), CategoryName(p), p.BrandId, BrandName(p, brands), p.Price, p.Area == Area.Intercom, p.InstallMinutes,
            p.IsAvailable, p.PropertyTypes.Select(t => t.ToString()).ToList(), p.Description, p.Includes, warranty, photos.Select(Image).ToList(),
            p.Usage?.ToString(), p.Usage == ProductUsage.Used ? p.Condition : null, warrantyLabel, p.ApartmentCapacity);

    public ProductAdminDto Admin(Product p, IReadOnlyDictionary<Guid, Brand> brands, IEnumerable<StoredFile> photos)
        => new(p.Id, p.Area.ToString(), p.Name, p.Model, p.Category?.ToString(), CategoryName(p), p.BrandId, BrandName(p, brands), p.Price, p.Stock,
            p.InstallMinutes, p.IsActive, p.Description, p.Includes, p.PropertyTypes.Select(t => t.ToString()).ToList(), p.Usage?.ToString(), p.Condition,
            photos.Select(Image).ToList(), p.ApartmentCapacity);
}
