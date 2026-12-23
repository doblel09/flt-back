using Flt.Application.Auth;
using Flt.Infrastructure.Auth;

namespace Flt.UnitTests.Auth;

/// <summary>La API no arranca con una clave de firma floja ni con tiempos absurdos.</summary>
public class AuthOptionsValidatorTests
{
    private const string GoodKey = "una-clave-larga-y-al-azar-para-firmar-0123456789";

    private static AuthOptions Options(Action<AuthOptions>? change = null)
    {
        var options = new AuthOptions { SigningKey = GoodKey };
        change?.Invoke(options);
        return options;
    }

    private static string[] Failures(AuthOptions options)
        => new AuthOptionsValidator().Validate(null, options).Failures?.ToArray() ?? [];

    [Fact]
    public void The_defaults_with_a_good_key_are_valid()
        => Assert.Empty(Failures(Options()));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_key_fails(string? key)
        => Assert.Contains("Auth:SigningKey es obligatoria", Assert.Single(Failures(Options(o => o.SigningKey = key))));

    [Fact]
    public void A_short_key_fails()
        => Assert.Contains("al menos 32", Assert.Single(Failures(Options(o => o.SigningKey = new string('a', 31)))));

    [Fact]
    public void A_32_character_key_is_enough()
        => Assert.Empty(Failures(Options(o => o.SigningKey = new string('a', 32))));

    [Theory]
    [InlineData("cambia-esto-cambia-esto-cambia-esto-cambia-esto")]
    [InlineData("CAMBIA-ESTO-cambia-esto-cambia-esto-cambia-esto")]
    public void The_example_value_fails(string key)
        => Assert.Contains("valor de ejemplo", Assert.Single(Failures(Options(o => o.SigningKey = key))));

    [Fact]
    public void Failure_messages_never_include_the_key()
    {
        var key = "cambia-esto-" + new string('x', 40);
        Assert.DoesNotContain(key, string.Join(" ", Failures(Options(o => o.SigningKey = key))));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(60, true)]
    [InlineData(120, true)]
    [InlineData(121, false)]
    [InlineData(-1, false)]
    public void The_totp_window_must_stay_in_range(int steps, bool valid)
        => Assert.Equal(valid, Failures(Options(o => o.TotpWindowSteps = steps)).Length == 0);

    [Fact]
    public void Durations_and_attempt_limits_must_be_positive()
    {
        var failures = Failures(Options(o =>
        {
            o.AccessTokenMinutes = 0;
            o.RefreshTokenDays = 0;
            o.PendingMinutes = 0;
            o.LockoutMaxAttempts = 0;
            o.LockoutMinutes = 0;
            o.SessionCleanup.IntervalMinutes = 0;
        }));

        Assert.Equal(6, failures.Length);
    }

    [Fact]
    public void The_defaults_are_the_ones_agreed_in_the_plan()
    {
        var options = new AuthOptions();
        Assert.Equal(TimeSpan.FromMinutes(15), options.AccessLifetime);
        Assert.Equal(TimeSpan.FromDays(7), options.RefreshLifetime);
        Assert.Equal(TimeSpan.FromMinutes(5), options.PendingLifetime);
        Assert.Equal(1, options.TotpWindowSteps);
        Assert.Equal(5, options.LockoutMaxAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), options.LockoutDuration);
        Assert.True(options.SecureCookies);
        Assert.True(options.SessionCleanup.Enabled);
        Assert.Equal(TimeSpan.FromHours(1), options.SessionCleanup.Interval);
        Assert.Equal(TimeSpan.FromDays(1), options.SessionCleanup.RevokedRetention);
    }
}
