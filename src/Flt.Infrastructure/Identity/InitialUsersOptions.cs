using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Identity;

/// <summary>
/// Usuarios iniciales. Los correos y la contraseña llegan del entorno (.env), nunca del repositorio.
/// </summary>
public sealed class InitialUsersOptions
{
    public const string SectionName = "InitialUsers";

    public InitialUserOptions Administrator { get; set; } = new() { Name = "Administrador" };
    public InitialUserOptions Technician { get; set; } = new() { Name = "Técnico" };
    public InitialUserOptions Salesperson { get; set; } = new() { Name = "Vendedor" };

    /// <summary>La misma para los tres. Solo se aplica al crear el usuario.</summary>
    public string? DefaultPassword { get; set; }
}

public sealed class InitialUserOptions
{
    public string? Email { get; set; }
    public string Name { get; set; } = "";
}

public sealed class InitialUsersOptionsValidator : IValidateOptions<InitialUsersOptions>
{
    public ValidateOptionsResult Validate(string? name, InitialUsersOptions options)
    {
        var failures = new List<string>();
        var entries = new (string Key, InitialUserOptions User)[]
        {
            ("Administrator", options.Administrator),
            ("Technician", options.Technician),
            ("Salesperson", options.Salesperson),
        };

        foreach (var (key, user) in entries)
        {
            if (string.IsNullOrWhiteSpace(user.Email) || !MailAddress.TryCreate(user.Email, out _))
                failures.Add($"Falta un correo válido en {InitialUsersOptions.SectionName}:{key}:Email.");
            if (string.IsNullOrWhiteSpace(user.Name))
                failures.Add($"Falta el nombre en {InitialUsersOptions.SectionName}:{key}:Name.");
        }

        var emails = entries.Select(e => e.User.Email?.Trim().ToUpperInvariant()).Where(e => !string.IsNullOrEmpty(e)).ToList();
        if (emails.Count != emails.Distinct().Count())
            failures.Add("Los tres correos de los usuarios iniciales deben ser distintos.");

        // Los mensajes no incluyen nunca el valor de la contraseña.
        var password = options.DefaultPassword;
        if (string.IsNullOrEmpty(password))
            failures.Add($"Falta {InitialUsersOptions.SectionName}:DefaultPassword.");
        else if (password.Contains(PlaceholderMarker, StringComparison.OrdinalIgnoreCase))
            failures.Add($"{InitialUsersOptions.SectionName}:DefaultPassword sigue siendo el texto de ejemplo.");
        else if (!PasswordPolicy.IsStrong(password))
            failures.Add($"{InitialUsersOptions.SectionName}:DefaultPassword es débil: usa al menos {PasswordPolicy.MinLength} caracteres con mayúscula, minúscula, número y símbolo.");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private const string PlaceholderMarker = PasswordPolicy.PlaceholderMarker;
}
