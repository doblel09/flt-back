using Flt.Application.Emails;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Flt.Infrastructure.Emails;

/// <summary>La API no arranca con una configuración de correo imposible. Los mensajes nunca incluyen la contraseña.</summary>
public sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        var failures = new List<string>();

        if (options.MaxAttempts is < 1 or > 10) failures.Add("Emails:MaxAttempts debe estar entre 1 y 10.");
        if (options.EffectiveRetryDelaysMinutes.Length == 0 || options.EffectiveRetryDelaysMinutes.Any(m => m <= 0))
            failures.Add("Emails:RetryDelaysMinutes necesita al menos una espera y todas mayores que cero.");
        if (options.Dispatch.IntervalSeconds <= 0) failures.Add("Emails:Dispatch:IntervalSeconds debe ser mayor que cero.");
        if (options.Dispatch.ClaimLeaseMinutes <= 0) failures.Add("Emails:Dispatch:ClaimLeaseMinutes debe ser mayor que cero.");
        if (options.Dispatch.BatchSize <= 0) failures.Add("Emails:Dispatch:BatchSize debe ser mayor que cero.");

        var smtp = options.Smtp;
        if (string.IsNullOrWhiteSpace(smtp.Host)) failures.Add("Emails:Smtp:Host es obligatorio.");
        if (smtp.Port is < 1 or > 65535) failures.Add("Emails:Smtp:Port debe estar entre 1 y 65535.");
        if (!Enum.IsDefined(smtp.Security)) failures.Add("Emails:Smtp:Security debe ser None, StartTls o SslOnConnect.");
        if (!MailboxAddress.TryParse(smtp.From, out _)) failures.Add("Emails:Smtp:From no es una dirección de correo válida.");
        if (!string.IsNullOrWhiteSpace(smtp.User) && string.IsNullOrEmpty(smtp.Password))
            failures.Add("Emails:Smtp:User necesita su Emails:Smtp:Password (EMAIL_SMTP_PASSWORD).");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
