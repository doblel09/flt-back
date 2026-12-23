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
        ProductCategory? category = null;
        PropertyType? propertyType = null;
        var invalid = new List<string>();
        if (!string.IsNullOrWhiteSpace(search.Category))
        {
            if (Enum.TryParse<ProductCategory>(search.Category, true, out var c) && Enum.IsDefined(c)) category = c; else invalid.Add("category");
        }

        if (!string.IsNullOrWhiteSpace(search.PropertyType))
        {
            if (Enum.TryParse<PropertyType>(search.PropertyType, true, out var t) && Enum.IsDefined(t)) propertyType = t; else invalid.Add("propertyType");
        }

        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest, "Revisa los filtros del catálogo.", new { fields = invalid });

        var query = search.Query?.Trim();
        var products = (await store.ListAsync(Area.Intercom, activeOnly: true, cancellationToken))
            .Where(p => p.IsPublicIntercom) // los repuestos (020) nunca se muestran al público
            .Where(p => category is null || p.Category == category)
            .Where(p => search.BrandId is null || p.BrandId == search.BrandId)
            .Where(p => search.MinPrice is null || p.Price >= search.MinPrice)
            .Where(p => search.MaxPrice is null || p.Price <= search.MaxPrice)
            // Sin tipos marcados, el producto sirve para cualquier inmueble.
            .Where(p => propertyType is null || p.PropertyTypes.Count == 0 || p.PropertyTypes.Contains(propertyType.Value))
            .Where(p => string.IsNullOrEmpty(query) || p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                        || (p.Model?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false))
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
        // Un producto inactivo, de electrónicos o inexistente es lo mismo para el público (EQU-08).
        if (product is null || !product.IsPublicIntercom)
            throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.ProductNotFound, "No encontramos ese equipo.");

        var brands = (await store.ListBrandsAsync(product.BrandId.HasValue ? [product.BrandId.Value] : [], cancellationToken)).ToDictionary(b => b.Id);
        var photos = (await store.ListPhotosAsync([product.Id], cancellationToken)).OrderBy(f => f.Position);
        var warranty = (await store.FindNewEquipmentWarrantyAsync(cancellationToken))?.BuildCatalogText();
        return _mapper.Detail(product, brands, photos, warranty);
    }
}
