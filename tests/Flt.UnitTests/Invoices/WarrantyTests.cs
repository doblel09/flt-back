using Flt.Domain.Invoices;

namespace Flt.UnitTests.Invoices;

/// <summary>GAR-01 y GAR-02: la garantía se propone solo si está configurada y su texto sale de los datos de Ajustes.</summary>
public class WarrantyTests
{
    [Fact]
    public void A_new_warranty_is_empty_and_is_not_proposed()
    {
        var warranty = Warranty.CreateEmpty(InvoiceType.Repair);

        Assert.False(warranty.IsConfigured);
        Assert.Null(warranty.Days);
    }

    [Fact]
    public void GAR_01_a_repair_warranty_says_until_when_it_is_valid_what_it_covers_and_what_not()
    {
        var warranty = Warranty.CreateEmpty(InvoiceType.Repair);
        warranty.Update(90, null, "la mano de obra y los repuestos cambiados.", "daños por agua o golpes");

        var text = warranty.BuildText(new DateOnly(2026, 12, 23));

        Assert.True(warranty.IsConfigured);
        Assert.Equal("Válida hasta el 23 de marzo de 2027. Cubre la mano de obra y los repuestos cambiados. No cubre daños por agua o golpes.", text);
    }

    [Fact]
    public void GAR_02_the_electronics_warranty_includes_the_policy_for_new_and_for_used()
    {
        var warranty = Warranty.CreateEmpty(InvoiceType.Electronics);
        warranty.Update(30, 7, null, null);

        var text = warranty.BuildText(new DateOnly(2026, 12, 23));

        Assert.Contains("nuevos: 30 días", text);
        Assert.Contains("usados: 7 días", text);
    }

    [Fact]
    public void Electronics_need_both_periods_to_be_configured()
    {
        var warranty = Warranty.CreateEmpty(InvoiceType.Electronics);
        warranty.Update(30, null, null, null);

        Assert.False(warranty.IsConfigured);
    }

    [Theory]
    [InlineData(-1, null, false)]
    [InlineData(0, null, true)]
    [InlineData(3651, null, false)]
    [InlineData(30, 3651, false)]
    [InlineData(30, 15, true)]
    public void The_days_are_validated(int days, int? usedDays, bool valid)
        => Assert.Equal(valid, Warranty.Validate(InvoiceType.Electronics, days, usedDays, null, null).Count == 0);

    [Fact]
    public void Coverage_and_exclusions_have_a_limit()
    {
        var tooLong = new string('a', Warranty.MaxTextLength + 1);

        Assert.Contains("coverage", Warranty.Validate(InvoiceType.Repair, 30, null, tooLong, null));
        Assert.Contains("exclusions", Warranty.Validate(InvoiceType.Repair, 30, null, null, tooLong));
    }
}
