using System.Net;
using Flt.Application.Common;
using Flt.Application.Files;
using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;

namespace Flt.Application.Catalog;

public sealed class CatalogService(IProductStore store, IFileStorage storage, StorageOptions options) : ICatalogService
{
    private readonly ProductMapper _mapper = new(storage, options);

    public async Task<IReadOnlyList<ProductSummaryDto>> SearchAsync(ProductSearch search, CancellationToken cancellationToken)
    {
        var invalid = new List<string>();
        var area = Area.Intercom;
        if (!string.IsNullOrWhiteSpace(search.Area))
        {
            if (Enum.TryParse<Area>(search.Area, true, out var a) && Enum.IsDefined(a) && !int.TryParse(search.Area, out _)) area = a; else invalid.Add("area");
        }

        var categories = ParseList<ProductCategory>(search.Category, "category", invalid);
        var usages = ParseList<ProductUsage>(search.Usage, "usage", invalid);
        // Las categorías de electrónicos y de intercomunicación no se mezclan: pedir una del otro área es un filtro mal hecho.
        if (area == Area.Electronics && categories.Any(c => !Product.IsElectronicsCategory(c))) invalid.Add("category");
        if (area == Area.Intercom && categories.Any(Product.IsElectronicsCategory)) invalid.Add("category");

        PropertyType? propertyType = null;
        if (!string.IsNullOrWhiteSpace(search.PropertyType))
        {
            if (Enum.TryParse<PropertyType>(search.PropertyType, true, out var t) && Enum.IsDefined(t)) propertyType = t; else invalid.Add("propertyType");
        }

        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Revisa los filtros del catálogo.", new { fields = invalid.Distinct().ToList() });

        var query = search.Query?.Trim();
        var products = (await store.ListAsync(area, activeOnly: true, cancellationToken))
            .Where(p => area == Area.Electronics ? p.IsPublicElectronics : p.IsPublicIntercom) // los repuestos (020) nunca se muestran al público
            .Where(p => categories.Count == 0 || (p.Category is { } c && categories.Contains(c)))
            .Where(p => usages.Count == 0 || (p.Usage is { } u && usages.Contains(u)))
            .Where(p => search.BrandId is null || area == Area.Electronics || p.BrandId == search.BrandId)
            .Where(p => search.MinPrice is null || p.Price >= search.MinPrice)
            .Where(p => search.MaxPrice is null || p.Price <= search.MaxPrice)
            // Sin tipos marcados, el producto sirve para cualquier inmueble.
            .Where(p => propertyType is null || area == Area.Electronics || p.PropertyTypes.Count == 0 || p.PropertyTypes.Contains(propertyType.Value))
            .Where(p => string.IsNullOrEmpty(query) || p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                        || (p.Model?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false)
                        || (p.BrandName?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false))
            .ToList();

        var brands = (await store.ListBrandsAsync(products.Where(p => p.BrandId.HasValue).Select(p => p.BrandId!.Value).Distinct().ToList(), cancellationToken))
            .ToDictionary(b => b.Id);
        var photos = (await store.ListPhotosAsync(products.Select(p => p.Id).ToList(), cancellationToken))
            .GroupBy(f => f.OwnerId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(f => f.Position).First());
        return products.Select(p => _mapper.Summary(p, brands, photos.GetValueOrDefault(p.Id))).ToList();
    }

    public async Task<ProductDetailDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var product = await store.FindAsync(id, cancellationToken);
        // Un producto inactivo, repuesto o inexistente es lo mismo para el público (EQU-08).
        if (product is null || !(product.IsPublicIntercom || product.IsPublicElectronics))
            throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.ProductNotFound, "No encontramos ese producto.");

        var brands = (await store.ListBrandsAsync(product.BrandId.HasValue ? [product.BrandId.Value] : [], cancellationToken)).ToDictionary(b => b.Id);
        var photos = (await store.ListPhotosAsync([product.Id], cancellationToken)).OrderBy(f => f.Position);
        var configured = product.Area == Area.Electronics
            ? await store.FindElectronicsWarrantyAsync(cancellationToken)
            : await store.FindNewEquipmentWarrantyAsync(cancellationToken);
        var used = product.Area == Area.Electronics && product.Usage == ProductUsage.Used;
        var warranty = configured?.BuildCatalogText(used);
        return _mapper.Detail(product, brands, photos, warranty, warranty is null ? null : configured!.CatalogLabel(used));
    }

    /// <summary>Valores separados por coma; uno que no existe marca el campo.</summary>
    private static List<T> ParseList<T>(string? text, string field, List<string> invalid) where T : struct, Enum
    {
        var values = new List<T>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<T>(part, true, out var value) && Enum.IsDefined(value) && !int.TryParse(part, out _)) values.Add(value); else invalid.Add(field);
        }

        return values;
    }
}
