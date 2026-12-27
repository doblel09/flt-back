using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Visits;

public sealed class TravelOptionsValidator : IValidateOptions<TravelOptions>
{
    public ValidateOptionsResult Validate(string? name, TravelOptions options)
    {
        if (!string.Equals(options.Provider, "Google", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(options.Provider, "StraightLine", StringComparison.OrdinalIgnoreCase))
            return ValidateOptionsResult.Fail("Travel:Provider debe ser Google o StraightLine.");

        if (options.Google.TimeoutSeconds is < 1 or > 60)
            return ValidateOptionsResult.Fail("Travel:Google:TimeoutSeconds debe estar entre 1 y 60.");

        if (options.Limits.PerSession < 1 || options.Limits.PerIp < 1)
            return ValidateOptionsResult.Fail("Travel:Limits:PerSession y PerIp deben ser al menos 1.");

        if (options.Limits.WindowHours is < 1 or > 168)
            return ValidateOptionsResult.Fail("Travel:Limits:WindowHours debe estar entre 1 y 168.");

        if (options.DailyLimit is < 1)
            return ValidateOptionsResult.Fail("Travel:DailyLimit debe ser al menos 1 (o estar vacío para no tener tope).");

        return ValidateOptionsResult.Success;
    }
}
