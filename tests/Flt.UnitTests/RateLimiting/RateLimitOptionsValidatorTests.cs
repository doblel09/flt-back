using Flt.Application.RateLimiting;
using Flt.Infrastructure.RateLimiting;

namespace Flt.UnitTests.RateLimiting;

/// <summary>LIM-04: los límites están en la configuración, y la API no arranca con unos imposibles.</summary>
public class RateLimitOptionsValidatorTests
{
    private static string[] Failures(RateLimitOptions options)
        => new RateLimitOptionsValidator().Validate(null, options).Failures?.ToArray() ?? [];

    [Fact]
    public void The_defaults_are_valid_and_nothing_is_trusted()
    {
        var options = new RateLimitOptions();

        Assert.Empty(Failures(options));
        Assert.Null(options.TrustedProxies);
        Assert.Equal((300, 60), (options.Panel.PermitLimit, options.Panel.WindowSeconds));
        Assert.Equal((120, 60), (options.Public.PermitLimit, options.Public.WindowSeconds));
        Assert.Equal((20, 60), (options.AuthAttempts.PermitLimit, options.AuthAttempts.WindowSeconds));
        Assert.Equal((5, 3600), (options.PasswordLink.PermitLimit, options.PasswordLink.WindowSeconds));
        Assert.Equal((5, 3600), (options.Orders.PermitLimit, options.Orders.WindowSeconds));
        Assert.Equal((30, 60), (options.Chatbot.PermitLimit, options.Chatbot.WindowSeconds));
    }

    public static TheoryData<string, Action<RateLimitOptions>> BadRules => new()
    {
        { "RateLimits:Panel:PermitLimit", o => o.Panel.PermitLimit = 0 },
        { "RateLimits:Panel:WindowSeconds", o => o.Panel.WindowSeconds = 0 },
        { "RateLimits:Public:PermitLimit", o => o.Public.PermitLimit = -1 },
        { "RateLimits:Public:WindowSeconds", o => o.Public.WindowSeconds = -5 },
        { "RateLimits:AuthAttempts:PermitLimit", o => o.AuthAttempts.PermitLimit = 0 },
        { "RateLimits:PasswordLink:WindowSeconds", o => o.PasswordLink.WindowSeconds = 0 },
        { "RateLimits:Orders:PermitLimit", o => o.Orders.PermitLimit = 0 },
        { "RateLimits:Chatbot:WindowSeconds", o => o.Chatbot.WindowSeconds = 0 },
        { "RateLimits:Orders:WindowSeconds", o => o.Orders.WindowSeconds = 86400 * 400 },
    };

    [Theory]
    [MemberData(nameof(BadRules))]
    public void A_limit_that_makes_no_sense_names_its_setting(string setting, Action<RateLimitOptions> change)
    {
        var options = new RateLimitOptions();
        change(options);

        Assert.Contains(Failures(options), f => f.Contains(setting));
    }

    [Fact]
    public void A_trusted_address_that_is_not_a_network_is_reported()
    {
        var options = new RateLimitOptions { TrustedProxies = ["10.0.0.0/8", "esto no es red"] };

        var failure = Assert.Single(Failures(options));
        Assert.Contains("RateLimits:TrustedProxies", failure);
        Assert.Contains("esto no es red", failure);
    }

    [Fact]
    public void Trusted_networks_and_single_addresses_are_valid()
        => Assert.Empty(Failures(new RateLimitOptions { TrustedProxies = ["10.0.0.0/8", "172.18.0.5", "fd00::/8"] }));

    [Fact]
    public void Every_problem_is_listed_at_once()
    {
        var options = new RateLimitOptions { TrustedProxies = ["mal"] };
        options.Panel.PermitLimit = 0;
        options.Orders.WindowSeconds = 0;

        Assert.Equal(3, Failures(options).Length);
    }
}
