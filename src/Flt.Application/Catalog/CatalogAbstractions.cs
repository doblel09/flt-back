using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Files;
using Flt.Domain.Invoices;
using Flt.Domain.Settings;

namespace Flt.Application.Catalog;

public interface IProductStore
{
    void Add(Product product);

    /// <summary>Con seguimiento, para cambiarlo.</summary>
    Task<Product?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Product>> ListAsync(Area area, bool activeOnly, CancellationToken cancellationToken);

    Task<IReadOnlyList<Brand>> ListBrandsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Las fotos de esos productos, en orden. Sin seguimiento.</summary>
    Task<IReadOnlyList<StoredFile>> ListPhotosAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    /// <summary>Con seguimiento: las fotos enlazadas al producto y las que se quieren enlazar.</summary>
    Task<IReadOnlyList<StoredFile>> ListPhotosForUpdateAsync(Guid productId, IReadOnlyCollection<Guid> wantedIds, CancellationToken cancellationToken);

    /// <summary>La garantía de equipos nuevos, sin crearla si no existe.</summary>
    Task<Warranty?> FindNewEquipmentWarrantyAsync(CancellationToken cancellationToken);

    /// <summary>La garantía de electrónicos (020), sin crearla si no existe.</summary>
    Task<Warranty?> FindElectronicsWarrantyAsync(CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

/// <summary>Qué áreas puede administrar quien pide. Lo decide el controlador con las políticas.</summary>
public sealed record ProductAccess(bool Intercom, bool Electronics)
{
    public bool Can(Area area) => area switch { Area.Intercom => Intercom, Area.Electronics => Electronics, _ => false };
}

public interface ICatalogService
{
    Task<IReadOnlyList<ProductSummaryDto>> SearchAsync(ProductSearch search, CancellationToken cancellationToken);

    Task<ProductDetailDto> GetAsync(Guid id, CancellationToken cancellationToken);
}

public interface IProductService
{
    Task<IReadOnlyList<ProductAdminDto>> ListAsync(string? area, ProductAccess access, CancellationToken cancellationToken);

    Task<ProductAdminDto> GetAsync(Guid id, ProductAccess access, CancellationToken cancellationToken);

    Task<ProductAdminDto> CreateAsync(SaveProductRequest request, ProductAccess access, CancellationToken cancellationToken);

    /// <summary>Editar y activar o desactivar: ambos cambian el producto con el mismo cuerpo.</summary>
    Task<ProductAdminDto> UpdateAsync(Guid id, SaveProductRequest request, ProductAccess access, CancellationToken cancellationToken);
}
