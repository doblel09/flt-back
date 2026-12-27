using Flt.Domain.Settings;

namespace Flt.Application.Settings;

/// <summary>Una restricción única (el nombre de una marca) falló al guardar porque otra petición se adelantó.</summary>
public sealed class DuplicateRecordException(Exception inner) : Exception("Ya existe un registro igual.", inner);

/// <summary>
/// Acceso a los ajustes. Lo que se cambia y su línea de historial se guardan juntos con <see cref="SaveAsync"/>,
/// en una sola transacción.
/// </summary>
public interface ISettingsStore
{
    /// <summary>Los registros únicos se crean con sus valores iniciales la primera vez que se piden.</summary>
    Task<ServiceRates> GetRatesAsync(CancellationToken cancellationToken);

    Task<BusinessProfile> GetBusinessAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Brand>> ListBrandsAsync(bool activeOnly, CancellationToken cancellationToken);

    Task<Brand?> FindBrandAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> BrandNameTakenAsync(string normalizedName, Guid? exceptId, CancellationToken cancellationToken);

    void AddBrand(Brand brand);

    Task<IReadOnlyList<BankAccount>> ListBankAccountsAsync(CancellationToken cancellationToken);

    Task<BankAccount?> FindBankAccountAsync(Guid id, CancellationToken cancellationToken);

    void AddBankAccount(BankAccount account);

    /// <exception cref="DuplicateRecordException">Otra petición creó antes una marca con el mismo nombre.</exception>
    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IRatesService
{
    Task<RatesDto> GetAsync(CancellationToken cancellationToken);

    Task<RatesDto> UpdateAsync(UpdateRatesRequest request, CancellationToken cancellationToken);
}

public interface IBrandService
{
    Task<IReadOnlyList<PublicBrandDto>> ListActiveAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<BrandDto>> ListAsync(CancellationToken cancellationToken);

    Task<BrandDto> CreateAsync(CreateBrandRequest request, CancellationToken cancellationToken);

    Task<BrandDto> UpdateAsync(Guid id, UpdateBrandRequest request, CancellationToken cancellationToken);
}

public interface IBusinessService
{
    Task<PublicBusinessDto> GetPublicAsync(CancellationToken cancellationToken);

    Task<BusinessProfileDto> GetProfileAsync(CancellationToken cancellationToken);

    Task<BusinessProfileDto> UpdateProfileAsync(UpdateBusinessProfileRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<BankAccountDto>> ListAccountsAsync(CancellationToken cancellationToken);

    Task<BankAccountDto> CreateAccountAsync(CreateBankAccountRequest request, CancellationToken cancellationToken);

    Task<BankAccountDto> UpdateAccountAsync(Guid id, UpdateBankAccountRequest request, CancellationToken cancellationToken);
}
