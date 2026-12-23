using Flt.Application.Settings;
using Flt.Domain.Settings;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Settings;

public sealed class SettingsStore(FltDbContext db) : ISettingsStore
{
    public async Task<ServiceRates> GetRatesAsync(CancellationToken cancellationToken)
    {
        var rates = await db.ServiceRates.FirstOrDefaultAsync(cancellationToken);
        if (rates is null)
        {
            rates = ServiceRates.CreateDefault();
            db.ServiceRates.Add(rates);
        }

        return rates;
    }

    public async Task<BusinessProfile> GetBusinessAsync(CancellationToken cancellationToken)
    {
        var profile = await db.BusinessProfiles.FirstOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            profile = BusinessProfile.CreateDefault();
            db.BusinessProfiles.Add(profile);
        }

        return profile;
    }

    public async Task<IReadOnlyList<Brand>> ListBrandsAsync(bool activeOnly, CancellationToken cancellationToken)
    {
        var brands = await db.Brands.Where(b => !activeOnly || b.IsActive).ToListAsync(cancellationToken);
        return brands.OrderBy(b => b.NormalizedName, StringComparer.Ordinal).ToList();
    }

    public Task<Brand?> FindBrandAsync(Guid id, CancellationToken cancellationToken)
        => db.Brands.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public Task<bool> BrandNameTakenAsync(string normalizedName, Guid? exceptId, CancellationToken cancellationToken)
        => db.Brands.AnyAsync(b => b.NormalizedName == normalizedName && b.Id != exceptId, cancellationToken);

    public void AddBrand(Brand brand) => db.Brands.Add(brand);

    public async Task<IReadOnlyList<BankAccount>> ListBankAccountsAsync(CancellationToken cancellationToken)
    {
        var accounts = await db.BankAccounts.ToListAsync(cancellationToken);
        return accounts.OrderByDescending(a => a.IsActive).ThenBy(a => a.Bank, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Number, StringComparer.Ordinal).ToList();
    }

    public Task<BankAccount?> FindBankAccountAsync(Guid id, CancellationToken cancellationToken)
        => db.BankAccounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public void AddBankAccount(BankAccount account) => db.BankAccounts.Add(account);

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (IsUniqueViolation(e))
        {
            throw new DuplicateRecordException(e);
        }
    }

    // PostgreSQL: 23505. SQLite (pruebas): error 19 con «UNIQUE constraint failed».
    private static bool IsUniqueViolation(DbUpdateException e)
        => e.InnerException is Npgsql.PostgresException { SqlState: "23505" }
           || e.InnerException?.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>
/// Crea los ajustes iniciales una sola vez: las tres marcas de reparación (REP-06) y los registros únicos.
/// Repetirlo no cambia nada, y no vuelve a poner una marca que el negocio ya quitó (solo actúa sobre una tabla vacía).
/// </summary>
public static class SettingsSeeder
{
    public static readonly string[] InitialBrands = ["Kocom", "Golmar", "Commax"];

    public static void Seed(FltDbContext db)
    {
        if (!db.ServiceRates.Any()) db.ServiceRates.Add(ServiceRates.CreateDefault());
        if (!db.BusinessProfiles.Any()) db.BusinessProfiles.Add(BusinessProfile.CreateDefault());
        // Las tres garantías nacen vacías: el negocio aún no define su duración ni su cobertura (015).
        foreach (var type in Enum.GetValues<Flt.Domain.Invoices.InvoiceType>().Where(t => !db.Warranties.Any(w => w.Type == t)))
            db.Warranties.Add(Flt.Domain.Invoices.Warranty.CreateEmpty(type));
        if (!db.Brands.Any())
            foreach (var name in InitialBrands)
                db.Brands.Add(Brand.Create(name));
        db.SaveChanges();
    }
}
