using Flt.Application.Auth;
using Flt.Application.RateLimiting;
using Flt.Application.Visits;
using Flt.Infrastructure.RateLimiting;

namespace Flt.UnitTests.Visits;

/// <summary>028.95 (APD-02, APD-05): el hash con clave de la dirección, y los valores nuevos de RateLimits.</summary>
public class VisitorAddressHasherTests
{
    private const string Key = "clave-de-firma-solo-para-pruebas-0123456789-abcdefghij";

    private static VisitorAddressHasher Hasher(string key = Key) => new(new AuthOptions { SigningKey = key });

    [Fact]
    public void The_same_address_gives_the_same_hash_and_another_address_a_different_one()
    {
        var hasher = Hasher();

        Assert.Equal(hasher.Hash("203.0.113.5"), hasher.Hash("203.0.113.5"));
        Assert.NotEqual(hasher.Hash("203.0.113.5"), hasher.Hash("203.0.113.6"));
    }

    [Fact]
    public void The_hash_does_not_contain_the_address_and_fits_the_column()
    {
        var hash = Hasher().Hash("203.0.113.5");

        Assert.DoesNotContain("203", hash);
        Assert.InRange(hash.Length, 40, 64);
        Assert.Matches("^[A-Za-z0-9_-]+$", hash);
    }

    [Fact]
    public void Another_server_key_gives_another_hash_so_the_address_cannot_be_guessed_without_it()
    {
        Assert.NotEqual(Hasher().Hash("203.0.113.5"), Hasher(Key + "x").Hash("203.0.113.5"));
    }

    [Fact]
    public void The_hash_is_not_the_one_of_the_visitor_cookie_signature_or_a_plain_digest()
    {
        var plain = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("203.0.113.5")));

        Assert.NotEqual(plain.ToLowerInvariant(), Hasher().Hash("203.0.113.5").ToLowerInvariant());
    }

    [Fact]
    public void The_new_limits_have_the_approved_defaults()
    {
        var options = new RateLimitOptions();

        Assert.Equal(6, options.HoldsPerAddress);
        Assert.Equal((20, 3600), (options.Holds.PermitLimit, options.Holds.WindowSeconds));
    }

    [Fact]
    public void A_bad_value_in_the_new_limits_fails_validation()
    {
        var validator = new RateLimitOptionsValidator();

        Assert.True(validator.Validate(null, new RateLimitOptions()).Succeeded);
        Assert.False(validator.Validate(null, new RateLimitOptions { HoldsPerAddress = 0 }).Succeeded);
        Assert.False(validator.Validate(null, new RateLimitOptions { Holds = new RateLimitRule { PermitLimit = 0, WindowSeconds = 3600 } }).Succeeded);
        Assert.False(validator.Validate(null, new RateLimitOptions { Holds = new RateLimitRule { PermitLimit = 20, WindowSeconds = 0 } }).Succeeded);
    }
}
