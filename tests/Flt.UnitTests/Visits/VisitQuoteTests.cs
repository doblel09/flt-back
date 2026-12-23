using Flt.Domain.Visits;

namespace Flt.UnitTests.Visits;

public class VisitQuoteTests
{
    [Theory]
    [InlineData(8440, 8.4)]
    [InlineData(8450, 8.5)]
    [InlineData(8449, 8.4)]
    [InlineData(15000, 15.0)]
    [InlineData(15049, 15.0)]
    [InlineData(15050, 15.1)]
    [InlineData(0, 0)]
    public void The_distance_is_rounded_to_one_decimal_half_up(int meters, double km)
        => Assert.Equal((decimal)km, VisitQuote.RoundKm(meters));

    [Fact]
    public void TAR_03_8_44_km_at_50_per_km_measures_8_4_and_charges_420_for_distance()
    {
        var quote = VisitQuote.Calculate(8440, baseFee: 1000, perKmFee: 50, coverageKm: 15);

        Assert.Equal(VisitQuoteStatus.Covered, quote.Status);
        Assert.Equal(8.4m, quote.DistanceKm);
        Assert.Equal(1000m, quote.BaseFee);
        Assert.Equal(420m, quote.DistanceFee);
        Assert.Equal(1420m, quote.Total);
    }

    [Theory]
    [InlineData(1000.50, 50, 8440, 1421)] // 1000.50 + 420 = 1420.50 → 1421
    [InlineData(1000, 50.25, 8440, 1422)] // 1000 + 8.4 × 50.25 = 1422.10 → 1422
    [InlineData(1000, 50.25, 8460, 1427)] // 1000 + 8.5 × 50.25 = 1427.125 → 1427
    public void The_total_is_rounded_to_the_peso(double baseFee, double perKm, int meters, int total)
        => Assert.Equal(total, VisitQuote.Calculate(meters, (decimal)baseFee, (decimal)perKm, 15).Total);

    [Fact]
    public void TAR_04_exactly_15_km_is_covered()
    {
        var quote = VisitQuote.Calculate(15000, 1000, 50, 15);

        Assert.Equal(VisitQuoteStatus.Covered, quote.Status);
        Assert.Equal(1750m, quote.Total);
    }

    [Fact]
    public void TAR_04_a_distance_that_rounds_to_15_0_is_covered_and_one_that_rounds_to_15_1_is_not()
    {
        Assert.Equal(VisitQuoteStatus.Covered, VisitQuote.Calculate(15049, 1000, 50, 15).Status);
        Assert.Equal(VisitQuoteStatus.OutOfZone, VisitQuote.Calculate(15050, 1000, 50, 15).Status);
        Assert.Equal(VisitQuoteStatus.OutOfZone, VisitQuote.Calculate(15100, 1000, 50, 15).Status);
    }

    [Fact]
    public void Out_of_the_zone_there_is_no_charge_only_the_distance()
    {
        var quote = VisitQuote.Calculate(22300, 1000, 50, 15);

        Assert.Equal(22.3m, quote.DistanceKm);
        Assert.Equal(0m, quote.BaseFee);
        Assert.Equal(0m, quote.DistanceFee);
        Assert.Equal(0m, quote.Total);
    }

    [Fact]
    public void The_coverage_is_the_one_the_business_set()
    {
        Assert.Equal(VisitQuoteStatus.Covered, VisitQuote.Calculate(20000, 1000, 50, 20).Status);
        Assert.Equal(VisitQuoteStatus.OutOfZone, VisitQuote.Calculate(20100, 1000, 50, 20).Status);
    }

    [Fact]
    public void A_visit_at_the_door_pays_only_the_base_fee()
        => Assert.Equal(1000m, VisitQuote.Calculate(0, 1000, 50, 15).Total);

    [Fact]
    public void Not_available_carries_no_amounts()
    {
        var quote = VisitQuote.NotAvailable();

        Assert.Equal(VisitQuoteStatus.Unavailable, quote.Status);
        Assert.Equal(0m, quote.Total);
    }
}
