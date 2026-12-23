using Flt.Application.Emails;

namespace Flt.UnitTests.Emails;

/// <summary>COR-01: cada plantilla recibe solo los datos de su modelo, y sin sus datos obligatorios no hay correo.</summary>
public class EmailModelsTests
{
    private static readonly DateTimeOffset Moment = new(2026, 3, 10, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_complete_create_password_model_has_nothing_missing()
        => Assert.Empty(new CreatePasswordModel { Link = "https://www.flt.example/x", ValidFor = TimeSpan.FromHours(1) }.MissingFields());

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_link_is_reported(string link)
        => Assert.Equal(["Link"], new CreatePasswordModel { Link = link, ValidFor = TimeSpan.FromHours(1) }.MissingFields());

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_validity_that_is_not_positive_is_reported(int minutes)
        => Assert.Equal(["ValidFor"], new CreatePasswordModel { Link = "https://www.flt.example/x", ValidFor = TimeSpan.FromMinutes(minutes) }.MissingFields());

    [Fact]
    public void Every_missing_field_is_listed()
        => Assert.Equal(["Link", "ValidFor"], new CreatePasswordModel { Link = "", ValidFor = TimeSpan.Zero }.MissingFields());

    [Fact]
    public void The_name_is_optional()
        => Assert.Empty(new CreatePasswordModel { Name = null, Link = "https://www.flt.example/x", ValidFor = TimeSpan.FromHours(1) }.MissingFields());

    [Fact]
    public void Password_changed_needs_its_date()
    {
        Assert.Empty(new PasswordChangedModel { ChangedAt = Moment }.MissingFields());
        Assert.Equal(["ChangedAt"], new PasswordChangedModel { ChangedAt = default }.MissingFields());
    }

    [Fact]
    public void The_exception_names_the_missing_fields()
    {
        var exception = new InvalidEmailModelException(["Link", "ValidFor"]);

        Assert.Contains("Link, ValidFor", exception.Message);
    }
}

public class EmailFailureMessagesTests
{
    [Theory]
    [InlineData(Flt.Domain.EmailFailureReason.ProviderUnavailable, "El servidor de correo no respondió")]
    [InlineData(Flt.Domain.EmailFailureReason.AddressRejected, "La dirección no existe")]
    [InlineData(Flt.Domain.EmailFailureReason.MissingData, "Faltó un dato para armar el correo")]
    [InlineData(Flt.Domain.EmailFailureReason.Unknown, "No se pudo enviar el correo")]
    public void Each_reason_has_a_plain_spanish_phrase(Flt.Domain.EmailFailureReason reason, string expected)
        => Assert.Equal(expected, EmailFailureMessages.For(reason));

    [Fact]
    public void A_missing_reason_falls_back_to_the_generic_phrase()
        => Assert.Equal("No se pudo enviar el correo", EmailFailureMessages.For(null));
}
