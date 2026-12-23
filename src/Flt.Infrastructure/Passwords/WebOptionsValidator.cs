using Flt.Application.Passwords;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Passwords;

/// <summary>Sin una dirección web válida no hay enlaces que enviar: la API no arranca.</summary>
public sealed class WebOptionsValidator : IValidateOptions<WebOptions>
{
    public ValidateOptionsResult Validate(string? name, WebOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
            return ValidateOptionsResult.Fail("Web:BaseUrl es obligatoria (variable WEB_BASE_URL del entorno), por ejemplo http://localhost:3000.");

        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return ValidateOptionsResult.Fail("Web:BaseUrl debe ser una dirección completa que empiece con http:// o https://.");

        return ValidateOptionsResult.Success;
    }
}
