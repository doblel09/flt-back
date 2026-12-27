using System.Net;
using Flt.Application.Audit;
using Flt.Application.Common;
using Flt.Domain.Settings;

namespace Flt.Application.Settings;

public sealed class BusinessService(ISettingsStore store, IAuditService audit) : IBusinessService
{
    /// <summary>El negocio atiende en Santo Domingo Este; la web muestra solo la ciudad.</summary>
    private const string City = "Santo Domingo Este";

    public async Task<PublicBusinessDto> GetPublicAsync(CancellationToken cancellationToken)
    {
        var profile = await store.GetBusinessAsync(cancellationToken);
        await store.SaveAsync(cancellationToken); // por si es la primera vez y el registro se acaba de crear
        return new PublicBusinessDto(profile.Name, profile.Phone ?? "", profile.WhatsApp ?? "", profile.Email ?? "", City);
    }

    public async Task<BusinessProfileDto> GetProfileAsync(CancellationToken cancellationToken)
    {
        var profile = await store.GetBusinessAsync(cancellationToken);
        await store.SaveAsync(cancellationToken); // por si es la primera vez y el registro se acaba de crear
        return ToDto(profile);
    }

    public async Task<BusinessProfileDto> UpdateProfileAsync(UpdateBusinessProfileRequest request, CancellationToken cancellationToken)
    {
        var profile = await store.GetBusinessAsync(cancellationToken);

        var invalid = BusinessProfile.Validate(request.Name, request.Email, request.Phone, request.WhatsApp, request.InvoiceAddress);
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidBusiness,
                "Revisa los datos del negocio: el nombre es obligatorio y el correo debe ser válido.", new { fields = invalid });

        var before = ToDto(profile);
        profile.Update(request.Name!, request.Email, request.Phone, request.WhatsApp, request.InvoiceAddress);
        var after = ToDto(profile);

        var id = profile.Id.ToString();
        Changed("Name", before.Name, after.Name, id);
        Changed("Email", before.Email, after.Email, id);
        Changed("Phone", before.Phone, after.Phone, id);
        Changed("WhatsApp", before.WhatsApp, after.WhatsApp, id);
        Changed("InvoiceAddress", before.InvoiceAddress, after.InvoiceAddress, id);

        await store.SaveAsync(cancellationToken);
        return after;
    }

    public async Task<IReadOnlyList<BankAccountDto>> ListAccountsAsync(CancellationToken cancellationToken)
        => (await store.ListBankAccountsAsync(cancellationToken)).Select(ToDto).ToList();

    public async Task<BankAccountDto> CreateAccountAsync(CreateBankAccountRequest request, CancellationToken cancellationToken)
    {
        EnsureValid(request.Bank, request.Number, request.Holder);

        var account = BankAccount.Create(request.Bank!, request.Number!, request.Holder!);
        store.AddBankAccount(account);
        audit.Record("BankAccount", account.Id.ToString(), "Created", null, account.Bank);
        await store.SaveAsync(cancellationToken);
        return ToDto(account);
    }

    public async Task<BankAccountDto> UpdateAccountAsync(Guid id, UpdateBankAccountRequest request, CancellationToken cancellationToken)
    {
        var account = await store.FindBankAccountAsync(id, cancellationToken)
            ?? throw new ApiException(HttpStatusCode.NotFound, ErrorCodes.BankAccountNotFound, "No se encontró esa cuenta.");
        EnsureValid(request.Bank, request.Number, request.Holder);

        var key = id.ToString();
        var (bank, number, holder) = (request.Bank!.Trim(), request.Number!.Trim(), request.Holder!.Trim());
        Changed("Bank", account.Bank, bank, key, "BankAccount");
        // El número completo no va al historial: solo sus últimas cifras.
        Changed("Number", Masked(account.Number), Masked(number), key, "BankAccount", compareWith: (account.Number, number));
        Changed("Holder", account.Holder, holder, key, "BankAccount");
        var isActive = request.IsActive!.Value;
        if (account.IsActive != isActive)
            audit.Record("BankAccount", key, isActive ? "Activated" : "Deactivated", account.Bank, account.Bank);

        account.Update(bank, number, holder, isActive);
        await store.SaveAsync(cancellationToken);
        return ToDto(account);
    }

    private static void EnsureValid(string? bank, string? number, string? holder)
    {
        var invalid = BankAccount.Validate(bank, number, holder);
        if (invalid.Count > 0)
            throw new ApiException(HttpStatusCode.BadRequest, ErrorCodes.InvalidBankAccount,
                "Completa el banco, el número de cuenta y el titular.", new { fields = invalid });
    }

    private void Changed(string field, string? oldValue, string? newValue, string id, string entity = "BusinessProfile", (string, string)? compareWith = null)
    {
        var (a, b) = compareWith ?? (oldValue ?? "", newValue ?? "");
        if (a != b) audit.Record(entity, id, $"Updated.{field}", oldValue, newValue);
    }

    private static string Masked(string number) => number.Length <= 4 ? "****" : "****" + number[^4..];

    private static BusinessProfileDto ToDto(BusinessProfile p) => new(p.Name, p.Email, p.Phone, p.WhatsApp, p.InvoiceAddress);

    private static BankAccountDto ToDto(BankAccount a) => new(a.Id, a.Bank, a.Number, a.Holder, a.IsActive);
}
