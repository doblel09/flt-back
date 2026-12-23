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

        return ValidateOptionsResult.Success;
    }
}
