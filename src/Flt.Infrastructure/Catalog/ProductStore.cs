using Flt.Application.Catalog;
using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Files;
using Flt.Domain.Invoices;
using Flt.Domain.Settings;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Catalog;

public sealed class ProductStore(FltDbContext db) : IProductStore
{
    public void Add(Product product) => db.Products.Add(product);

    public Task<Product?> FindAsync(Guid id, CancellationToken cancellationToken)
        => db.Products.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Product>> ListAsync(Area area, bool activeOnly, CancellationToken cancellationToken)
    {
        var products = await db.Products.AsNoTracking().Where(p => p.Area == area && (!activeOnly || p.IsActive)).ToListAsync(cancellationToken);
        return products.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id).ToList();
    }

    public async Task<IReadOnlyList<Brand>> ListBrandsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        => ids.Count == 0 ? [] : await db.Brands.AsNoTracking().Where(b => ids.Contains(b.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StoredFile>> ListPhotosAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0) return [];
        var files = await db.Files.AsNoTracking()
            .Where(f => f.OwnerKind == "Product" && f.OwnerId != null && productIds.Contains(f.OwnerId.Value)).ToListAsync(cancellationToken);
        return files.OrderBy(f => f.Position).ToList();
    }

    public async Task<IReadOnlyList<StoredFile>> ListPhotosForUpdateAsync(Guid productId, IReadOnlyCollection<Guid> wantedIds, CancellationToken cancellationToken)
        => await db.Files.Where(f => (f.OwnerKind == "Product" && f.OwnerId == productId) || wantedIds.Contains(f.Id)).ToListAsync(cancellationToken);

    public Task<Warranty?> FindNewEquipmentWarrantyAsync(CancellationToken cancellationToken)
        => db.Warranties.AsNoTracking().FirstOrDefaultAsync(w => w.Type == InvoiceType.NewEquipment, cancellationToken);

    public Task<Warranty?> FindElectronicsWarrantyAsync(CancellationToken cancellationToken)
        => db.Warranties.AsNoTracking().FirstOrDefaultAsync(w => w.Type == InvoiceType.Electronics, cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
