using System.Text;
using Flt.Domain;

namespace Flt.UnitTests.Domain;

/// <summary>USR-01: el segundo paso es un código por tiempo (RFC 6238) que no se puede usar dos veces.</summary>
public class TotpTests
{
    // Clave de prueba de la RFC 6238 (SHA-1): "12345678901234567890".
    private static readonly byte[] RfcKey = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    [InlineData(20000000000L, "353130")]
    public void Matches_the_RFC_6238_test_vectors(long unixSeconds, string expected)
        => Assert.Equal(expected, Totp.ComputeCode(RfcKey, unixSeconds / Totp.StepSeconds));

    [Fact]
    public void Codes_keep_their_leading_zeros()
        => Assert.Equal(6, Totp.ComputeCode(RfcKey, 1234567890L / 30).Length);

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1111111111L);

    [Fact]
    public void The_current_code_matches_its_own_step()
        => Assert.Equal(Totp.StepFor(Now), Totp.FindMatchingStep(RfcKey, "050471", Now, 1, null));

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void The_window_accepts_one_step_before_and_after(int offset)
    {
        var code = Totp.ComputeCode(RfcKey, Totp.StepFor(Now) + offset);
        Assert.Equal(Totp.StepFor(Now) + offset, Totp.FindMatchingStep(RfcKey, code, Now, 1, null));
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(2)]
    public void A_code_outside_the_window_does_not_match(int offset)
        => Assert.Null(Totp.FindMatchingStep(RfcKey, Totp.ComputeCode(RfcKey, Totp.StepFor(Now) + offset), Now, 1, null));

    [Fact]
    public void A_wrong_code_does_not_match()
        => Assert.Null(Totp.FindMatchingStep(RfcKey, "000000", Now, 1, null));

    [Fact]
    public void A_code_made_with_another_key_does_not_match()
    {
        var other = Encoding.ASCII.GetBytes("another-secret-key!!");
        Assert.Null(Totp.FindMatchingStep(RfcKey, Totp.ComputeCode(other, Totp.StepFor(Now)), Now, 1, null));
    }

    [Fact]
    public void A_step_that_was_already_used_does_not_match_again()
    {
        var step = Totp.StepFor(Now);
        Assert.Null(Totp.FindMatchingStep(RfcKey, Totp.ComputeCode(RfcKey, step), Now, 1, step));
    }

    [Fact]
    public void A_step_older_than_the_last_used_one_does_not_match_even_inside_the_window()
    {
        var step = Totp.StepFor(Now);
        Assert.Null(Totp.FindMatchingStep(RfcKey, Totp.ComputeCode(RfcKey, step - 1), Now, 1, step));
    }

    [Fact]
    public void A_later_step_matches_after_an_earlier_one_was_used()
    {
        var step = Totp.StepFor(Now);
        Assert.Equal(step + 1, Totp.FindMatchingStep(RfcKey, Totp.ComputeCode(RfcKey, step + 1), Now, 1, step));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("abcdef")]
    public void Malformed_codes_do_not_match(string code)
        => Assert.Null(Totp.FindMatchingStep(RfcKey, code, Now, 1, null));

    [Fact]
    public void Surrounding_spaces_in_the_code_are_ignored()
        => Assert.NotNull(Totp.FindMatchingStep(RfcKey, " 050471 ", Now, 1, null));

    [Fact]
    public void Base32_round_trips_and_ignores_case_and_spaces()
    {
        var text = Base32.Encode(RfcKey);
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", text);
        Assert.Equal(RfcKey, Base32.Decode(text.ToLowerInvariant()));
        Assert.Equal(RfcKey, Base32.Decode("GEZD GNBV-GY3T QOJQ GEZD GNBV GY3T QOJQ"));
    }

    [Fact]
    public void Base32_rejects_other_characters()
        => Assert.Throws<FormatException>(() => Base32.Decode("ABC1"));
}
