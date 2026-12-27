using System.Globalization;
using System.Net;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Application.Files;
using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Files;
using Flt.Domain.Orders;

namespace Flt.Application.Catalog;

public sealed class ProductService(IProductStore store, IAuditService audit, IClock clock, IFileStorage storage, StorageOptions options) : IProductService
{
    private const string Entity = "Product";
    public const string PhotoOwner = "Product";

    private readonly ProductMapper _mapper = new(storage, options);

    public async Task<IReadOnlyList<ProductAdminDto>> ListAsync(string? area, ProductAccess access, CancellationToken cancellationToken)
    {
        // Sin área, la primera que puede ver quien pide: el técnico, intercomunicación; el vendedor, electrónicos.
        var target = string.IsNullOrWhiteSpace(area)
            ? (access.Intercom ? Area.Intercom : Area.Electronics)
            : ParseArea(area) ?? throw Invalid("area");
        Require(access, target);
        var products = await store.ListAsync(target, activeOnly: false, cancellationToken);
        return await ToAdminAsync(products, cancellationToken);
    }

    public async Task<ProductAdminDto> GetAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var product = await FindAsync(id, access, cancellationToken);
        return (await ToAdminAsync([product], cancellationToken)).Single();
    }

    public async Task<ProductAdminDto> CreateAsync(SaveProductRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var input = ToInput(request, out var invalid);
        if (input.Area is { } area) Require(access, area);
        await ValidateAsync(input, request, invalid, null, cancellationToken);

        var product = Product.Create(input, clock.UtcNow.UtcDateTime);
        store.Add(product);
        var key = product.Id.ToString();
        audit.Record(Entity, key, "Created", null, product.Name);
        var photoIds = request.PhotoIds ?? [];
        await ReplacePhotosAsync(product, photoIds, cancellationToken);
        if (photoIds.Count > 0) audit.Record(Entity, key, "Updated.Photos", null, string.Join(',', photoIds));
        if (product.IsActive) audit.Record(Entity, key, "Activated", null, product.Name);
        await store.SaveAsync(cancellationToken);
        return (await ToAdminAsync([product], cancellationToken)).Single();
    }

    public async Task<ProductAdminDto> UpdateAsync(Guid id, SaveProductRequest request, ProductAccess access, CancellationToken cancellationToken)
    {
        var product = await FindAsync(id, access, cancellationToken);
        var input = ToInput(request, out var invalid);
        if (input.Area is not null && input.Area != product.Area) invalid.Add("area"); // el área no cambia
        await ValidateAsync(input, request, invalid, product, cancellationToken);

        var before = Snapshot(product);
        var wasActive = product.IsActive;
        product.Update(input with { Area = product.Area });
        var key = product.Id.ToString();
        var after = Snapshot(product);
        foreach (var (field, old) in before)
        {
            var now = after[field];
            if (old != now) audit.Record(Entity, key, $"Updated.{field}", old, now);
        }

        if (wasActive != product.IsActive) audit.Record(Entity, key, product.IsActive ? "Activated" : "Deactivated", product.Name, product.Name);

        var photoIds = request.PhotoIds;
        if (photoIds is not null)
        {
            var oldPhotos = string.Join(',', (await store.ListPhotosAsync([product.Id], cancellationToken)).OrderBy(f => f.Position).Select(f => f.Id));
            await ReplacePhotosAsync(product, photoIds, cancellationToken);
            var newPhotos = string.Join(',', photoIds);
            if (oldPhotos != newPhotos) audit.Record(Entity, key, "Updated.Photos", oldPhotos.Length == 0 ? null : oldPhotos, newPhotos.Length == 0 ? null : newPhotos);
        }

        await store.SaveAsync(cancellationToken);
        return (await ToAdminAsync([product], cancellationToken)).Single();
    }

    // Los datos que se vigilan en el historial: una línea por cada uno que cambió (SEG-03).
    private static Dictionary<string, string?> Snapshot(Product p) => new()
    {
        ["Name"] = p.Name, ["Model"] = p.Model, ["Category"] = p.Category?.ToString(), ["BrandId"] = p.BrandId?.ToString(), ["BrandName"] = p.BrandName,
        ["Price"] = p.Price.ToString("0.##", CultureInfo.InvariantCulture), ["Stock"] = p.Stock.ToString(CultureInfo.InvariantCulture),
        ["InstallMinutes"] = p.InstallMinutes.ToString(CultureInfo.InvariantCulture), ["Description"] = p.Description, ["Includes"] = p.Includes,
        ["PropertyTypes"] = p.PropertyTypesText.Length == 0 ? null : p.PropertyTypesText, ["Usage"] = p.Usage?.ToString(), ["Condition"] = p.Condition,
        ["ApartmentCapacity"] = p.ApartmentCapacity?.ToString(CultureInfo.InvariantCulture),
    };

    private async Task<Product> FindAsync(Guid id, ProductAccess access, CancellationToken cancellationToken)
    {
        var product = await store.FindAsync(id, cancellationToken)
                      ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.ProductNotFound, "No encontramos ese producto.");
        Require(access, product.Area);
        return product;
    }

    private static void Require(ProductAccess access, Area area)
    {
        if (!access.Can(area))
            throw new ApiException(HttpStatusCode.Forbidden, ErrorCodes.AccessDenied, "No tienes permiso para administrar los productos de esa área.");
    }

    private static Area? ParseArea(string? value)
        => Enum.TryParse<Area>(value, true, out var a) && Enum.IsDefined(a) && !int.TryParse(value, out _) ? a : null;

    private static ProductInput ToInput(SaveProductRequest r, out List<string> invalid)
    {
        invalid = [];
        var area = ParseArea(r.Area);
        if (area is null) invalid.Add("area");
        ProductCategory? category = null;
        if (!string.IsNullOrWhiteSpace(r.Category))
        {
            if (Enum.TryParse<ProductCategory>(r.Category, true, out var c) && Enum.IsDefined(c) && !int.TryParse(r.Category, out _)) category = c; else invalid.Add("category");
        }

        ProductUsage? usage = null;
        if (!string.IsNullOrWhiteSpace(r.Usage))
        {
            if (Enum.TryParse<ProductUsage>(r.Usage, true, out var u) && Enum.IsDefined(u) && !int.TryParse(r.Usage, out _)) usage = u; else invalid.Add("usage");
        }

        var types = new List<PropertyType>();
        foreach (var text in r.PropertyTypes ?? [])
        {
            if (Enum.TryParse<PropertyType>(text, true, out var t) && Enum.IsDefined(t) && !int.TryParse(text, out _)) types.Add(t); else invalid.Add("propertyTypes");
        }

        return new ProductInput(area, r.Name, r.Model, category, r.BrandId, r.Price, r.Stock, r.InstallMinutes, r.IsActive, r.Description, r.Includes, types, usage, r.Condition, r.BrandName, r.ApartmentCapacity);
    }

    private async Task ValidateAsync(ProductInput input, SaveProductRequest request, List<string> invalid, Product? current, CancellationToken cancellationToken)
    {
        // El área puede venir mal y ya está marcada: las demás reglas solo corren con un área válida.
        if (input.Area is not null) invalid.AddRange(Product.Validate(input));
        else invalid.AddRange(Product.Validate(input with { Area = Area.Intercom }).Where(f => f != "category" && f != "usage"));
        if ((request.PhotoIds?.Count ?? 0) > Product.MaxPhotos || request.PhotoIds?.Distinct().Count() != request.PhotoIds?.Count) invalid.Add("photoIds");
        if (input.BrandId is { } brandId && current?.BrandId != brandId
            && (await store.ListBrandsAsync([brandId], cancellationToken)).Count == 0) invalid.Add("brandId");
        if (invalid.Count > 0) throw Invalid(invalid.Distinct().ToArray());
    }

    /// <summary>Enlaza las fotos pedidas, en orden, y suelta las que ya no están (la limpieza de 011 las borra).</summary>
    private async Task ReplacePhotosAsync(Product product, IReadOnlyList<Guid> wanted, CancellationToken cancellationToken)
    {
        var files = await store.ListPhotosForUpdateAsync(product.Id, wanted, cancellationToken);
        foreach (var id in wanted)
        {
            var file = files.FirstOrDefault(f => f.Id == id);
            if (file is null || file.Purpose != FilePurpose.ProductPhoto || (file.IsLinked && file.OwnerId != product.Id))
                throw Invalid("photoIds");
        }

        foreach (var file in files.Where(f => f.OwnerId == product.Id && !wanted.Contains(f.Id))) file.Unlink();
        for (var i = 0; i < wanted.Count; i++) files.First(f => f.Id == wanted[i]).LinkTo(PhotoOwner, product.Id, i);
    }

    private async Task<IReadOnlyList<ProductAdminDto>> ToAdminAsync(IReadOnlyList<Product> products, CancellationToken cancellationToken)
    {
        var brands = (await store.ListBrandsAsync(products.Where(p => p.BrandId.HasValue).Select(p => p.BrandId!.Value).Distinct().ToList(), cancellationToken))
            .ToDictionary(b => b.Id);
        var photos = (await store.ListPhotosAsync(products.Select(p => p.Id).ToList(), cancellationToken))
            .GroupBy(f => f.OwnerId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(f => f.Position).ToList());
        return products.Select(p => _mapper.Admin(p, brands, photos.GetValueOrDefault(p.Id) ?? [])).ToList();
    }

    private static ApiException Invalid(params string[] fields)
        => new(HttpStatusCode.BadRequest, ErrorCodes.InvalidProduct,
            "Revisa el producto: el nombre, el precio, la existencia y los minutos de instalación son necesarios, y las fotos, hasta 6.", new { fields });
}
