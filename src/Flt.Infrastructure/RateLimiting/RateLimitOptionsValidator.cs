using Flt.Application.RateLimiting;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.RateLimiting;

/// <summary>LIM-04: un límite imposible o una dirección de confianza mal escrita impiden arrancar la API.</summary>
public sealed class RateLimitOptionsValidator : IValidateOptions<RateLimitOptions>
{
    private const int MaxWindowSeconds = 86400 * 31;

    public ValidateOptionsResult Validate(string? name, RateLimitOptions options)
    {
        var failures = new List<string>();
        Check(failures, nameof(options.Panel), options.Panel);
        Check(failures, nameof(options.Public), options.Public);
        Check(failures, nameof(options.AuthAttempts), options.AuthAttempts);
        Check(failures, nameof(options.PasswordLink), options.PasswordLink);
        Check(failures, nameof(options.Orders), options.Orders);
        Check(failures, nameof(options.Chatbot), options.Chatbot);
        Check(failures, nameof(options.ChatbotKey), options.ChatbotKey);
        Check(failures, nameof(options.ChatbotDrafts), options.ChatbotDrafts);
        Check(failures, nameof(options.DraftLinks), options.DraftLinks);
        Check(failures, nameof(options.Uploads), options.Uploads);
        Check(failures, nameof(options.Holds), options.Holds);
        if (options.HoldsPerAddress < 1)
            failures.Add("RateLimits:HoldsPerAddress debe ser 1 o más.");

        foreach (var proxy in VisitorAddress.SplitEntries(options.TrustedProxies))
            if (VisitorAddress.ParseNetwork(proxy) is null)
                failures.Add($"RateLimits:TrustedProxies tiene «{proxy}», que no es una dirección ni una red (por ejemplo 10.0.0.0/8).");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(List<string> failures, string policy, RateLimitRule rule)
    {
        if (rule.PermitLimit < 1)
            failures.Add($"RateLimits:{policy}:PermitLimit debe ser 1 o más.");
        if (rule.WindowSeconds is < 1 or > MaxWindowSeconds)
            failures.Add($"RateLimits:{policy}:WindowSeconds debe estar entre 1 y {MaxWindowSeconds} segundos.");
    }
}
