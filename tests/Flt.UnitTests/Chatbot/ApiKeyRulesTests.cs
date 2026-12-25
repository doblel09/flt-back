using Flt.Domain.Chatbot;

namespace Flt.UnitTests.Chatbot;

/// <summary>BOT-02 y BOT-10: las reglas de la clave del chatbot.</summary>
public class ApiKeyRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);

    private static (ApiKey Key, string Secret) NewKey(string name = "n8n producción")
    {
        var secret = ApiKey.GenerateSecret();
        return (ApiKey.Create(name, secret, Guid.NewGuid(), Now), secret);
    }

    [Fact]
    public void A_generated_secret_starts_with_the_prefix_and_carries_256_bits()
    {
        var secret = ApiKey.GenerateSecret();

        Assert.StartsWith("flt_bot_", secret);
        var random = secret["flt_bot_".Length..];
        Assert.Equal(43, random.Length); // 32 bytes en base64url, sin relleno
        Assert.Matches("^[A-Za-z0-9_-]+$", random);
    }

    [Fact]
    public void Generated_secrets_are_never_repeated()
        => Assert.Equal(500, Enumerable.Range(0, 500).Select(_ => ApiKey.GenerateSecret()).Distinct().Count());

    [Fact]
    public void The_hash_is_stable_hexadecimal_sha256_and_changes_with_one_letter()
    {
        var hash = ApiKey.ComputeHash("flt_bot_abc");

        Assert.Equal(hash, ApiKey.ComputeHash("flt_bot_abc"));
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.NotEqual(hash, ApiKey.ComputeHash("flt_bot_abd"));
        // SHA-256 de «abc», un valor conocido.
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", ApiKey.ComputeHash("abc"));
    }

    [Fact]
    public void A_created_key_keeps_only_the_hash_and_the_first_twelve_letters()
    {
        var (key, secret) = NewKey();

        Assert.Equal(secret[..12], key.Prefix);
        Assert.Equal(ApiKey.ComputeHash(secret), key.KeyHash);
        Assert.DoesNotContain(secret, key.KeyHash);
        Assert.True(key.IsActive);
        Assert.Equal(ApiKeyScope.Chatbot, key.Scope);
        Assert.Equal(Now, key.CreatedAtUtc);
        Assert.Null(key.LastUsedAtUtc);
        Assert.Null(key.RevokedAtUtc);
    }

    [Fact]
    public void Only_the_active_key_with_that_hash_matches()
    {
        var (key, secret) = NewKey();
        var hash = ApiKey.ComputeHash(secret);

        Assert.True(key.Matches(hash));
        Assert.False(key.Matches(ApiKey.ComputeHash(secret + "x")));
        Assert.False(key.Matches(""));
        Assert.False(key.Matches(hash[..^1] + (hash[^1] == 'a' ? 'b' : 'a')));
        Assert.False(key.Matches(hash.ToUpperInvariant() + "00"));

        key.Revoke(Guid.NewGuid(), Now);

        Assert.False(key.Matches(hash)); // anulada: ya no valida
    }

    [Fact]
    public void Revoking_is_idempotent_and_keeps_who_and_when_of_the_first_time()
    {
        var (key, _) = NewKey();
        var first = Guid.NewGuid();

        Assert.True(key.Revoke(first, Now.AddHours(1)));
        Assert.False(key.Revoke(Guid.NewGuid(), Now.AddHours(2)));

        Assert.False(key.IsActive);
        Assert.Equal(first, key.RevokedByUserId);
        Assert.Equal(Now.AddHours(1), key.RevokedAtUtc);
    }

    [Theory]
    [InlineData(null, ApiKeyNameProblem.Empty)]
    [InlineData("", ApiKeyNameProblem.Empty)]
    [InlineData("   ", ApiKeyNameProblem.Empty)]
    [InlineData("n8n", ApiKeyNameProblem.None)]
    public void The_name_is_required(string? name, ApiKeyNameProblem expected) => Assert.Equal(expected, ApiKey.CheckName(name));

    [Fact]
    public void The_name_has_at_most_fifty_letters_after_cleaning()
    {
        Assert.Equal(ApiKeyNameProblem.None, ApiKey.CheckName(new string('a', 50)));
        Assert.Equal(ApiKeyNameProblem.TooLong, ApiKey.CheckName(new string('a', 51)));
        Assert.Equal(ApiKeyNameProblem.None, ApiKey.CheckName("  " + new string('a', 50) + "  "));
    }

    [Fact]
    public void The_name_is_cleaned_of_extra_spaces()
    {
        Assert.Equal("n8n producción", ApiKey.CleanName("   n8n    producción  "));
        var (key, _) = NewKey("  n8n   prueba ");
        Assert.Equal("n8n prueba", key.Name);
    }

    [Fact]
    public void Creating_with_a_bad_name_or_a_bad_secret_is_refused()
    {
        Assert.Throws<ArgumentException>(() => ApiKey.Create("", ApiKey.GenerateSecret(), Guid.NewGuid(), Now));
        Assert.Throws<ArgumentException>(() => ApiKey.Create("n8n", "no-es-una-clave", Guid.NewGuid(), Now));
    }

    [Fact]
    public void The_last_use_is_recorded_at_most_once_a_minute()
    {
        var (key, _) = NewKey();

        Assert.True(key.ShouldRecordUse(Now));
        key.RecordUse(Now);
        Assert.False(key.ShouldRecordUse(Now.AddSeconds(59)));
        Assert.True(key.ShouldRecordUse(Now.AddSeconds(60)));
        Assert.Equal(Now, key.LastUsedAtUtc);
    }
}
