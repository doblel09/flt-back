using System.Net;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Domain.Settings;

namespace Flt.Application.Settings;

public sealed class BrandService(ISettingsStore store, IAuditService audit) : IBrandService
{
    private const string Entity = "Brand";

    public async Task<IReadOnlyList<PublicBrandDto>> ListActiveAsync(CancellationToken cancellationToken)
        => (await store.ListBrandsAsync(activeOnly: true, cancellationToken)).Select(b => new PublicBrandDto(b.Id, b.Name)).ToList();

    public async Task<IReadOnlyList<BrandDto>> ListAsync(CancellationToken cancellationToken)
        => (await store.ListBrandsAsync(activeOnly: false, cancellationToken)).Select(ToDto).ToList();

    public async Task<BrandDto> CreateAsync(CreateBrandRequest request, CancellationToken cancellationToken)
    {
        await EnsureNameAsync(request.Name, exceptId: null, cancellationToken);

        var brand = Brand.Create(request.Name!);
        store.AddBrand(brand);
        audit.Record(Entity, brand.Id.ToString(), "Created", null, brand.Name);
        await SaveAsync(cancellationToken);
        return ToDto(brand);
    }

    public async Task<BrandDto> UpdateAsync(Guid id, UpdateBrandRequest request, CancellationToken cancellationToken)
    {
        var brand = await store.FindBrandAsync(id, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.BrandNotFound, "No se encontró esa marca.");
        await EnsureNameAsync(request.Name, id, cancellationToken);

        var newName = Brand.Clean(request.Name);
        var key = id.ToString();
        if (brand.Name != newName)
        {
            audit.Record(Entity, key, "Renamed", brand.Name, newName);
            brand.Rename(newName);
        }

        var isActive = request.IsActive!.Value;
        if (brand.IsActive != isActive)
        {
            audit.Record(Entity, key, isActive ? "Activated" : "Deactivated", brand.Name, brand.Name);
            brand.SetActive(isActive);
        }

        await SaveAsync(cancellationToken);
        return ToDto(brand);
    }

    private async Task EnsureNameAsync(string? name, Guid? exceptId, CancellationToken cancellationToken)
    {
        switch (Brand.Check(name))
        {
            case BrandNameProblem.Empty or BrandNameProblem.TooLong:
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidBrand,
                    $"Escribe el nombre de la marca, de hasta {Brand.MaxNameLength} caracteres.", new { fields = new[] { "name" } });
            case BrandNameProblem.Reserved:
                throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.ReservedBrand,
                    "«Otra» ya aparece siempre al final de la lista. Usa otro nombre.", new { fields = new[] { "name" } });
        }

        if (await store.BrandNameTakenAsync(Brand.Normalize(name), exceptId, cancellationToken))
            throw Duplicate();
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await store.SaveAsync(cancellationToken);
        }
        catch (DuplicateRecordException)
        {
            throw Duplicate(); // otra petición creó antes la misma marca
        }
    }

    private static ApiException Duplicate()
        => new(HttpStatusCode.Conflict, ErrorCodes.DuplicateBrand, "Esa marca ya existe.");

    private static BrandDto ToDto(Brand b) => new(b.Id, b.Name, b.IsActive);
}
