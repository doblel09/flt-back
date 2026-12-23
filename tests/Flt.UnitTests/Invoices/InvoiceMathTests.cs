using Flt.Domain.Invoices;

namespace Flt.UnitTests.Invoices;

/// <summary>FAC-03, FAC-04 y FAC-06: el cálculo del total, el descuento y el estado según el saldo.</summary>
public class InvoiceMathTests
{
    [Fact]
    public void FAC_03_the_subtotal_adds_quantity_times_price_of_every_line()
        => Assert.Equal(3000m, InvoiceMath.Subtotal([(2, 1000m), (1, 500m), (5, 100m)]));

    [Fact]
    public void FAC_03_the_total_is_lines_plus_distance_minus_discount()
        => Assert.Equal(3250m, InvoiceMath.Total(subtotal: 3000m, travelFee: 350m, discount: 100m, evaluationDiscount: 0m));

    [Fact]
    public void FAC_03_the_discount_may_equal_the_amount_but_not_exceed_it()
    {
        Assert.True(InvoiceMath.DiscountIsAllowed(1500m, 1500m));
        Assert.True(InvoiceMath.DiscountIsAllowed(1500m, 0m));
        Assert.False(InvoiceMath.DiscountIsAllowed(1500m, 1500.01m));
        Assert.False(InvoiceMath.DiscountIsAllowed(1500m, -1m));
    }

    [Fact]
    public void FAC_04_a_paid_visit_is_discounted_in_full()
    {
        var evaluation = InvoiceMath.EvaluationDiscount(amountAfterDiscount: 5000m, visitFee: 1420m, visitPaid: true);

        Assert.Equal(1420m, evaluation);
        Assert.Equal(3580m, InvoiceMath.Total(5000m, 0m, 0m, evaluation));
    }

    [Fact]
    public void FAC_04_an_unpaid_visit_is_not_discounted_nor_charged_apart()
    {
        var evaluation = InvoiceMath.EvaluationDiscount(5000m, 1420m, visitPaid: false);

        Assert.Equal(0m, evaluation);
        Assert.Equal(5000m, InvoiceMath.Total(5000m, 0m, 0m, evaluation));
    }

    [Fact]
    public void FAC_04_the_evaluation_discount_never_leaves_a_negative_total()
        => Assert.Equal(1000m, InvoiceMath.EvaluationDiscount(1000m, 1420m, visitPaid: true));

    [Theory]
    [InlineData(3580, 0, InvoiceStatus.Issued)]
    [InlineData(3580, 2000, InvoiceStatus.PartiallyPaid)]
    [InlineData(3580, 3579.99, InvoiceStatus.PartiallyPaid)]
    [InlineData(3580, 3580, InvoiceStatus.Paid)]
    [InlineData(0, 0, InvoiceStatus.Paid)]
    public void FAC_06_the_status_follows_the_balance(double total, double paid, InvoiceStatus expected)
        => Assert.Equal(expected, InvoiceMath.StatusFor((decimal)total, (decimal)paid));

    [Theory]
    [InlineData(0, true)]
    [InlineData(1500.5, true)]
    [InlineData(1500.555, false)]
    [InlineData(-1, false)]
    [InlineData(100_000_000, false)]
    public void Money_has_up_to_two_decimals_and_a_ceiling(double amount, bool valid)
        => Assert.Equal(valid, InvoiceMath.IsMoney((decimal)amount));

    [Fact]
    public void Numbers_show_four_digits() => Assert.Equal("0001", InvoiceMath.FormatNumber(1));

    [Theory]
    [InlineData("Fuente de poder", 1, 2000, true)]
    [InlineData("", 1, 2000, false)]
    [InlineData("   ", 1, 2000, false)]
    [InlineData("Cable", 0, 2000, false)]
    [InlineData("Cable", 10000, 2000, false)]
    [InlineData("Cable", 1, -1, false)]
    [InlineData("Cable", 1, 10.123, false)]
    public void A_line_needs_a_description_a_quantity_and_a_price(string description, int quantity, double price, bool valid)
        => Assert.Equal(valid, InvoiceLine.IsValid(description, quantity, (decimal)price));
}
