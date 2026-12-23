namespace Flt.Domain.Settings;

/// <summary>Una cuenta donde el cliente puede transferir. Quitarla la desactiva.</summary>
public sealed class BankAccount
{
    public const int MaxBankLength = 80;
    public const int MaxNumberLength = 40;
    public const int MaxHolderLength = 120;

    // Para EF Core.
    private BankAccount() { }

    public Guid Id { get; private set; }
    public string Bank { get; private set; } = "";
    public string Number { get; private set; } = "";
    public string Holder { get; private set; } = "";
    public bool IsActive { get; private set; }

    /// <summary>Los campos que no valen (bank, number, holder). Vacío si todo está bien.</summary>
    public static IReadOnlyList<string> Validate(string? bank, string? number, string? holder)
    {
        var invalid = new List<string>();
        if (!Fits(bank, MaxBankLength)) invalid.Add("bank");
        if (!Fits(number, MaxNumberLength)) invalid.Add("number");
        if (!Fits(holder, MaxHolderLength)) invalid.Add("holder");
        return invalid;
    }

    private static bool Fits(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max;

    public static BankAccount Create(string bank, string number, string holder)
    {
        EnsureValid(bank, number, holder);
        return new BankAccount { Id = Guid.NewGuid(), Bank = bank.Trim(), Number = number.Trim(), Holder = holder.Trim(), IsActive = true };
    }

    public void Update(string bank, string number, string holder, bool isActive)
    {
        EnsureValid(bank, number, holder);
        Bank = bank.Trim();
        Number = number.Trim();
        Holder = holder.Trim();
        IsActive = isActive;
    }

    private static void EnsureValid(string? bank, string? number, string? holder)
    {
        var invalid = Validate(bank, number, holder);
        if (invalid.Count > 0)
            throw new ArgumentException("Estos campos no valen: " + string.Join(", ", invalid) + ".");
    }
}
