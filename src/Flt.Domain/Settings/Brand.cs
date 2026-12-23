namespace Flt.Domain.Settings;

public enum BrandNameProblem { None, Empty, TooLong, Reserved }

/// <summary>
/// Una marca de la lista del cliente al pedir una reparación (REP-06). Quitarla la desactiva: lo que ya la usa la conserva.
/// «Otra» no es una marca: la agrega siempre el formulario al final.
/// </summary>
public sealed class Brand
{
    public const int MaxNameLength = 50;
    public const string Reserved = "Otra";

    // Para EF Core.
    private Brand() { }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = "";

    /// <summary>El nombre en mayúsculas, para que «kocom» y «Kocom» sean la misma marca.</summary>
    public string NormalizedName { get; private set; } = "";

    public bool IsActive { get; private set; }

    /// <summary>Sin espacios al inicio ni al final y con un solo espacio entre palabras.</summary>
    public static string Clean(string? name)
        => string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static BrandNameProblem Check(string? name)
    {
        var clean = Clean(name);
        if (clean.Length == 0) return BrandNameProblem.Empty;
        if (clean.Length > MaxNameLength) return BrandNameProblem.TooLong;
        return Normalize(clean) == Normalize(Reserved) ? BrandNameProblem.Reserved : BrandNameProblem.None;
    }

    public static string Normalize(string? name) => Clean(name).ToUpperInvariant();

    public static Brand Create(string name)
    {
        EnsureValid(name);
        var clean = Clean(name);
        return new Brand { Id = Guid.NewGuid(), Name = clean, NormalizedName = Normalize(clean), IsActive = true };
    }

    public void Rename(string name)
    {
        EnsureValid(name);
        Name = Clean(name);
        NormalizedName = Normalize(name);
    }

    private static void EnsureValid(string? name)
    {
        var problem = Check(name);
        if (problem != BrandNameProblem.None)
            throw new ArgumentException($"El nombre de la marca no vale: {problem}.", nameof(name));
    }

    public void SetActive(bool isActive) => IsActive = isActive;
}
