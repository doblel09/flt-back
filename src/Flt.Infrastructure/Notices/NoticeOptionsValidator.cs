using System.Net;
using Flt.Application.Notices;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Notices;

/// <summary>
/// AVI-04, AVI-07: la API arranca sin dirección (no se envía nada). Con dirección, exige un secreto de verdad y que la dirección sea https
/// (http solo para <c>localhost</c>, una dirección de bucle o un nombre interno sin punto, como un contenedor <c>n8n</c>).
/// </summary>
public sealed class NoticeOptionsValidator : IValidateOptions<NoticeOptions>
{
    public const int MinSecretLength = 16;

    public ValidateOptionsResult Validate(string? name, NoticeOptions options)
    {
        var failures = new List<string>();
        if (options.MaxRetryHours is < 1 or > 72) failures.Add("Notices:MaxRetryHours debe estar entre 1 y 72.");
        if (options.RequestTimeoutSeconds is < 1 or > 60) failures.Add("Notices:RequestTimeoutSeconds debe estar entre 1 y 60.");
        if (options.PollSeconds is < 1 or > 3600) failures.Add("Notices:PollSeconds debe estar entre 1 y 3600.");
        if (options.BatchSize is < 1 or > 500) failures.Add("Notices:BatchSize debe estar entre 1 y 500.");

        if (options.IsConfigured)
        {
            if (!Uri.TryCreate(options.WebhookUrl!.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo))
                failures.Add("Notices:WebhookUrl debe ser una dirección completa con https:// (variable Notices__WebhookUrl), sin usuario ni contraseña.");
            else if (uri.Scheme == "http" && !IsLocal(uri))
                failures.Add("Notices:WebhookUrl debe empezar con https://; http solo se permite para localhost o un nombre interno sin punto.");

            var secret = options.SigningSecret ?? "";
            if (secret.Length < MinSecretLength || secret.Contains("cambia-esto", StringComparison.OrdinalIgnoreCase))
                failures.Add($"Con Notices:WebhookUrl hace falta Notices:SigningSecret (variable Notices__SigningSecret): al menos {MinSecretLength} caracteres al azar y que no diga «cambia-esto».");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsLocal(Uri uri)
        => uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (!uri.Host.Contains('.') && !IPAddress.TryParse(uri.Host, out _));
}
