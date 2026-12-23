using Flt.Domain.Settings;

namespace Flt.UnitTests.Settings;

/// <summary>TAR-01 y TAR-02: el punto de partida y las tarifas.</summary>
public class ServiceRatesTests
{
    private static IReadOnlyList<string> Check(decimal baseFee = 1000m, decimal perKm = 50m, int coverage = 15, int buffer = 15, double? lat = 18.48, double? lng = -69.93)
        => ServiceRates.Validate(baseFee, perKm, coverage, buffer, lat, lng);

    [Fact]
    public void A_new_record_has_zero_fees_15_km_15_minutes_and_no_start_point()
    {
        var rates = ServiceRates.CreateDefault();

        Assert.Equal(0m, rates.BaseFee);
        Assert.Equal(0m, rates.PerKmFee);
        Assert.Equal(15, rates.CoverageKm);
        Assert.Equal(15, rates.BufferMinutes);
        Assert.Null(rates.StartLatitude);
        Assert.Null(rates.StartLongitude);
        Assert.False(rates.HasStartPoint);
        Assert.Empty(ServiceRates.Validate(rates.BaseFee, rates.PerKmFee, rates.CoverageKm, rates.BufferMinutes, null, null));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1000.50, 50.25)]
    [InlineData(10_000_000, 10_000_000)]
    public void Fees_accept_zero_or_more_up_to_two_decimals(double baseFee, double perKm)
        => Assert.Empty(Check(baseFee: (decimal)baseFee, perKm: (decimal)perKm));

    [Fact]
    public void A_negative_base_fee_is_rejected_by_name()
        => Assert.Equal(["baseFee"], Check(baseFee: -0.01m));

    [Fact]
    public void A_negative_fee_per_kilometer_is_rejected_by_name()
        => Assert.Equal(["perKmFee"], Check(perKm: -1m));

    [Theory]
    [InlineData("1000.123")]
    [InlineData("10000000.01")]
    public void Fees_with_more_than_two_decimals_or_above_the_limit_are_rejected(string fee)
        => Assert.Equal(["baseFee"], Check(baseFee: decimal.Parse(fee, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(501)]
    public void Coverage_must_be_between_1_and_500_km(int coverage)
        => Assert.Equal(["coverageKm"], Check(coverage: coverage));

    [Theory]
    [InlineData(-1)]
    [InlineData(241)]
    public void The_margin_between_visits_must_be_between_0_and_240_minutes(int buffer)
        => Assert.Equal(["bufferMinutes"], Check(buffer: buffer));

    [Fact]
    public void A_zero_margin_is_allowed()
        => Assert.Empty(Check(buffer: 0));

    [Theory]
    [InlineData(-90.01)]
    [InlineData(90.01)]
    public void Latitude_must_be_between_minus_90_and_90(double latitude)
        => Assert.Equal(["startLatitude"], Check(lat: latitude));

    [Theory]
    [InlineData(-180.01)]
    [InlineData(180.01)]
    public void Longitude_must_be_between_minus_180_and_180(double longitude)
        => Assert.Equal(["startLongitude"], Check(lng: longitude));

    [Fact]
    public void The_extremes_are_valid()
        => Assert.Empty(Check(lat: -90, lng: 180));

    [Fact]
    public void Only_one_coordinate_flags_the_missing_one()
    {
        Assert.Equal(["startLongitude"], Check(lat: 18.48, lng: null));
        Assert.Equal(["startLatitude"], Check(lat: null, lng: -69.93));
    }

    [Fact]
    public void No_coordinates_at_all_is_valid_and_just_means_no_visits()
        => Assert.Empty(Check(lat: null, lng: null));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Coordinates_that_are_not_numbers_are_rejected(double value)
        => Assert.Equal(["startLatitude"], Check(lat: value));

    [Fact]
    public void Every_wrong_field_is_listed_at_once()
        => Assert.Equal(["baseFee", "perKmFee", "coverageKm", "bufferMinutes", "startLatitude", "startLongitude"],
            Check(baseFee: -1, perKm: -1, coverage: 0, buffer: -1, lat: 100, lng: 200));

    [Fact]
    public void Updating_changes_the_values_and_having_a_point_turns_visits_on()
    {
        var rates = ServiceRates.CreateDefault();

        rates.Update(1000m, 50m, 20, 10, 18.4861, -69.9312);

        Assert.Equal((1000m, 50m, 20, 10), (rates.BaseFee, rates.PerKmFee, rates.CoverageKm, rates.BufferMinutes));
        Assert.True(rates.HasStartPoint);
        Assert.Equal((18.4861, -69.9312), (rates.StartLatitude, rates.StartLongitude));
    }

    [Fact]
    public void Updating_with_no_coordinates_removes_the_point()
    {
        var rates = ServiceRates.CreateDefault();
        rates.Update(1m, 1m, 15, 15, 18.4861, -69.9312);

        rates.Update(1m, 1m, 15, 15, null, null);

        Assert.False(rates.HasStartPoint);
    }

    [Fact]
    public void Updating_with_wrong_values_throws_and_changes_nothing()
    {
        var rates = ServiceRates.CreateDefault();
        rates.Update(1000m, 50m, 20, 10, 18.4861, -69.9312);

        Assert.Throws<ArgumentException>(() => rates.Update(-1m, 50m, 20, 10, 18.4861, -69.9312));

        Assert.Equal(1000m, rates.BaseFee);
    }
}
