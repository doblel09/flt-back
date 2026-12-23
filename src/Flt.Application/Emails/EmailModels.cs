namespace Flt.Application.Emails;

/// <summary>Los datos de un correo. Cada plantilla recibe solo los de su modelo (COR-01).</summary>
public interface IEmailModel
{
    /// <summary>Nombres de los datos obligatorios que faltan. Si hay alguno, el correo no se genera.</summary>
    IReadOnlyList<string> MissingFields();
}

/// <summary>«Crea tu contraseña»: el enlace llega ya armado (se genera al enviar y no se guarda).</summary>
public sealed record CreatePasswordModel : IEmailModel
{
    /// <summary>Si no hay nombre, el correo no lleva saludo.</summary>
    public string? Name { get; init; }

    public required string Link { get; init; }

    public required TimeSpan ValidFor { get; init; }

    public IReadOnlyList<string> MissingFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(Link)) missing.Add(nameof(Link));
        if (ValidFor <= TimeSpan.Zero) missing.Add(nameof(ValidFor));
        return missing;
    }
}

/// <summary>«Tu contraseña cambió»: avisa del cambio, con la fecha, y de que se cerraron las sesiones.</summary>
public sealed record PasswordChangedModel : IEmailModel
{
    public string? Name { get; init; }

    public required DateTimeOffset ChangedAt { get; init; }

    public IReadOnlyList<string> MissingFields()
        => ChangedAt == default ? [nameof(ChangedAt)] : [];
}
