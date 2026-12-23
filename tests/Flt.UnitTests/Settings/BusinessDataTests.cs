using Flt.Domain.Settings;

namespace Flt.UnitTests.Settings;

/// <summary>Datos del negocio y cuentas bancarias.</summary>
public class BusinessDataTests
{
    [Fact]
    public void A_new_profile_only_knows_the_name_and_invents_nothing_else()
    {
        var profile = BusinessProfile.CreateDefault();

        Assert.Equal("FLT Technologies", profile.Name);
        Assert.Null(profile.Email);
        Assert.Null(profile.Phone);
        Assert.Null(profile.WhatsApp);
        Assert.Null(profile.InvoiceAddress);
    }

    [Fact]
    public void A_complete_profile_is_valid()
        => Assert.Empty(BusinessProfile.Validate("FLT Technologies", "ventas@flt.example", "809-555-0100", "809-555-0100", "Calle 1, Santo Domingo Este"));

    [Fact]
    public void Everything_but_the_name_is_optional()
        => Assert.Empty(BusinessProfile.Validate("FLT", null, null, null, null));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void The_name_is_required(string? name)
        => Assert.Equal(["name"], BusinessProfile.Validate(name, null, null, null, null));

    [Theory]
    [InlineData("sin-arroba")]
    [InlineData("a@")]
    [InlineData("@flt.example")]
    [InlineData("dos@@flt.example")]
    [InlineData("con espacio@flt.example")]
    public void An_email_that_is_not_an_email_is_rejected(string email)
        => Assert.Equal(["email"], BusinessProfile.Validate("FLT", email, null, null, null));

    [Fact]
    public void Fields_over_their_length_are_rejected_by_name()
    {
        Assert.Equal(["name"], BusinessProfile.Validate(new string('a', 121), null, null, null, null));
        Assert.Equal(["phone"], BusinessProfile.Validate("FLT", null, new string('1', 31), null, null));
        Assert.Equal(["whatsApp"], BusinessProfile.Validate("FLT", null, null, new string('1', 31), null));
        Assert.Equal(["invoiceAddress"], BusinessProfile.Validate("FLT", null, null, null, new string('a', 301)));
    }

    [Fact]
    public void Updating_trims_and_turns_blank_optionals_into_nothing()
    {
        var profile = BusinessProfile.CreateDefault();

        profile.Update("  FLT Technologies ", " ventas@flt.example ", "  ", "809-555-0100", "");

        Assert.Equal("FLT Technologies", profile.Name);
        Assert.Equal("ventas@flt.example", profile.Email);
        Assert.Null(profile.Phone);
        Assert.Equal("809-555-0100", profile.WhatsApp);
        Assert.Null(profile.InvoiceAddress);
    }

    [Fact]
    public void Updating_with_a_wrong_value_throws_and_changes_nothing()
    {
        var profile = BusinessProfile.CreateDefault();

        Assert.Throws<ArgumentException>(() => profile.Update("", null, null, null, null));

        Assert.Equal("FLT Technologies", profile.Name);
    }

    [Fact]
    public void A_bank_account_needs_bank_number_and_holder()
    {
        Assert.Empty(BankAccount.Validate("Banco Popular", "123456789", "FLT Technologies SRL"));
        Assert.Equal(["bank", "number", "holder"], BankAccount.Validate("", " ", null));
    }

    [Fact]
    public void Bank_account_fields_have_a_length_limit()
    {
        Assert.Equal(["bank"], BankAccount.Validate(new string('a', 81), "1", "t"));
        Assert.Equal(["number"], BankAccount.Validate("b", new string('1', 41), "t"));
        Assert.Equal(["holder"], BankAccount.Validate("b", "1", new string('a', 121)));
    }

    [Fact]
    public void Creating_a_bank_account_trims_and_leaves_it_active()
    {
        var account = BankAccount.Create(" Banco Popular ", " 123456789 ", " FLT SRL ");

        Assert.NotEqual(Guid.Empty, account.Id);
        Assert.Equal(("Banco Popular", "123456789", "FLT SRL"), (account.Bank, account.Number, account.Holder));
        Assert.True(account.IsActive);
    }

    [Fact]
    public void Updating_a_bank_account_can_deactivate_it_and_bad_values_throw()
    {
        var account = BankAccount.Create("Banco Popular", "123", "FLT");

        account.Update("Banreservas", "456", "FLT SRL", false);

        Assert.Equal(("Banreservas", "456", "FLT SRL", false), (account.Bank, account.Number, account.Holder, account.IsActive));
        Assert.Throws<ArgumentException>(() => account.Update("", "456", "FLT SRL", true));
        Assert.Throws<ArgumentException>(() => BankAccount.Create("", "1", "t"));
    }
}
