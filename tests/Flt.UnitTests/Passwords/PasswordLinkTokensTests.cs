using System.Text.RegularExpressions;
using Flt.Infrastructure.Identity;

namespace Flt.UnitTests.Passwords;

/// <summary>USR-07: el token del enlace vence, se invalida solo y no se puede falsificar. No se guarda en ningún lado.</summary>
public class PasswordLinkTokensTests
{
    private const string Key = "una-clave-larga-y-al-azar-para-firmar-0123456789";
    private const string Stamp = "SELLO-DE-SEGURIDAD-1";
    private static readonly Guid User = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private static string Token(DateTimeOffset? at = null) => PasswordLinkTokens.Create(Key, User, Stamp, at ?? Now);

    [Fact]
    public void A_fresh_token_is_valid_and_names_its_user()
    {
        var token = Token();

        Assert.Equal(User, PasswordLinkTokens.ReadUserId(token));
        Assert.True(PasswordLinkTokens.IsValid(Key, token, User, Stamp, Now, Hour));
    }

    [Fact]
    public void It_only_uses_characters_that_are_safe_in_a_link()
        => Assert.Matches(new Regex("^[A-Za-z0-9_.-]+$"), Token());

    [Fact]
    public void It_does_not_contain_the_security_stamp()
        => Assert.DoesNotContain(Stamp, Token());

    [Fact]
    public void It_is_valid_up_to_the_hour_and_not_a_second_after()
    {
        var token = Token();

        Assert.True(PasswordLinkTokens.IsValid(Key, token, User, Stamp, Now + Hour, Hour));
        Assert.False(PasswordLinkTokens.IsValid(Key, token, User, Stamp, Now + Hour + TimeSpan.FromSeconds(1), Hour));
    }

    [Fact]
    public void A_token_from_the_future_is_rejected()
        => Assert.False(PasswordLinkTokens.IsValid(Key, Token(Now + TimeSpan.FromMinutes(10)), User, Stamp, Now, Hour));

    [Fact]
    public void A_new_security_stamp_invalidates_it()
        => Assert.False(PasswordLinkTokens.IsValid(Key, Token(), User, "SELLO-NUEVO", Now, Hour));

    [Fact]
    public void Another_key_does_not_validate_it()
        => Assert.False(PasswordLinkTokens.IsValid("otra-clave-larga-y-al-azar-9876543210-abcdef", Token(), User, Stamp, Now, Hour));

    [Fact]
    public void It_does_not_validate_for_another_user()
        => Assert.False(PasswordLinkTokens.IsValid(Key, Token(), Guid.NewGuid(), Stamp, Now, Hour));

    [Fact]
    public void Two_tokens_for_different_moments_differ()
        => Assert.NotEqual(Token(), Token(Now.AddSeconds(1)));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Changing_any_part_of_it_makes_it_invalid(int part)
    {
        var parts = Token().Split('.');
        parts[part] = part == 0 ? Guid.NewGuid().ToString("N") : part == 1 ? (long.Parse(parts[1]) + 100).ToString() : "A" + parts[2][1..];
        var tampered = string.Join('.', parts);

        Assert.False(PasswordLinkTokens.IsValid(Key, tampered, User, Stamp, Now, Hour));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("basura")]
    [InlineData("a.b.c")]
    [InlineData("11111111222233334444555555555555.abc.def")]
    [InlineData("....")]
    public void Garbage_never_validates_and_never_throws(string? token)
    {
        _ = PasswordLinkTokens.ReadUserId(token); // no lanza
        Assert.False(PasswordLinkTokens.IsValid(Key, token, User, Stamp, Now, Hour));
    }

    [Fact]
    public void A_token_made_by_hand_with_the_right_shape_but_no_key_is_rejected()
        => Assert.False(PasswordLinkTokens.IsValid(Key, $"{User:N}.{Now.ToUnixTimeSeconds()}.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", User, Stamp, Now, Hour));
}
