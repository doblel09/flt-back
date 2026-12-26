using Flt.Domain.Orders;

namespace Flt.UnitTests.Orders;

public class RepairRequestRulesTests
{
    private static RepairRequestInput Valid(Func<RepairRequestInput, RepairRequestInput>? change = null)
    {
        var input = new RepairRequestInput(false, null, [RepairSymptom.NoRing], null, PropertyType.House, "Calle 1 #2", "Santo Domingo Este", 18.48, -69.83,
            "Ana Pérez", "809 555 0100", "ana@correo.com", PaymentMethod.Cash, true, 0);
        return change is null ? input : change(input);
    }

    [Fact]
    public void A_complete_request_has_no_invalid_fields() => Assert.Empty(RepairRequestRules.InvalidFields(Valid()));

    [Fact]
    public void REP_01_every_required_field_is_checked_in_screen_order()
    {
        var empty = new RepairRequestInput(false, null, [], null, null, null, null, null, null, null, null, null, null, false, 0);

        Assert.Equal(["symptoms", "propertyType", "address", "city", "location", "name", "phone", "paymentMethod", "acceptedTerms"], RepairRequestRules.InvalidFields(empty));
    }

    [Fact]
    public void REP_08_the_email_is_optional_but_a_written_one_must_be_valid()
    {
        Assert.Empty(RepairRequestRules.InvalidFields(Valid(r => r with { Email = null })));
        Assert.Empty(RepairRequestRules.InvalidFields(Valid(r => r with { Email = "" })));
        Assert.Empty(RepairRequestRules.InvalidFields(Valid(r => r with { Email = "   " })));
        Assert.Equal(["email"], RepairRequestRules.InvalidFields(Valid(r => r with { Email = "ana@" })));
        Assert.Equal(["phone"], RepairRequestRules.InvalidFields(Valid(r => r with { Phone = null, Email = null })));
    }

    [Theory]
    [InlineData("809-555-0100", "8095550100")]
    [InlineData("8095550100", "8095550100")]
    [InlineData("+1 (809) 555-0100", "8095550100")]
    public void REP_08_the_same_phone_written_differently_normalizes_to_the_same_digits(string input, string expected)
        => Assert.Equal(expected, RepairRequestRules.NormalizePhone(input));

    [Fact]
    public void REP_06_other_brand_needs_a_written_name()
    {
        Assert.Equal(["otherBrand"], RepairRequestRules.InvalidFields(Valid(r => r with { IsOtherBrand = true, OtherBrand = "  " })));
        Assert.Empty(RepairRequestRules.InvalidFields(Valid(r => r with { IsOtherBrand = true, OtherBrand = "Fermax" })));
        Assert.Empty(RepairRequestRules.InvalidFields(Valid(r => r with { IsOtherBrand = false, OtherBrand = null })));
    }

    [Fact]
    public void REP_07_other_problem_needs_a_description_but_other_symptoms_do_not()
    {
        Assert.Equal(["description"], RepairRequestRules.InvalidFields(Valid(r => r with { Symptoms = [RepairSymptom.Other], Description = " " })));
        Assert.Empty(RepairRequestRules.InvalidFields(Valid(r => r with { Symptoms = [RepairSymptom.Other, RepairSymptom.NoAudio], Description = "Se apaga con la lluvia" })));
        Assert.Empty(RepairRequestRules.InvalidFields(Valid(r => r with { Symptoms = [RepairSymptom.NoAudio], Description = null })));
    }

    [Fact]
    public void SEG_05_the_visit_needs_address_city_and_a_valid_point_but_references_are_optional()
    {
        Assert.Equal(["city"], RepairRequestRules.InvalidFields(Valid(r => r with { City = " " })));
        Assert.Equal(["address"], RepairRequestRules.InvalidFields(Valid(r => r with { Address = "" })));
        Assert.Equal(["location"], RepairRequestRules.InvalidFields(Valid(r => r with { Latitude = 91 })));
        Assert.Equal(["location"], RepairRequestRules.InvalidFields(Valid(r => r with { Longitude = null })));
        Assert.Equal(["location"], RepairRequestRules.InvalidFields(Valid(r => r with { Latitude = double.NaN })));
    }

    [Fact]
    public void SEG_06_terms_must_be_accepted() => Assert.Equal(["acceptedTerms"], RepairRequestRules.InvalidFields(Valid(r => r with { AcceptedTerms = false })));

    [Fact]
    public void REP_02_at_most_three_photos() => Assert.Equal(["photos"], RepairRequestRules.InvalidFields(Valid(r => r with { PhotoCount = 4 })));

    [Theory]
    [InlineData("809 555 0100", "8095550100")]
    [InlineData("(829) 555-0100", "8295550100")]
    [InlineData("+1 849 555 0100", "8495550100")]
    [InlineData("18095550100", "8095550100")]
    [InlineData("555 0100", null)]
    [InlineData("212 555 0100", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Phones_are_dominican_with_ten_digits(string? input, string? expected) => Assert.Equal(expected, RepairRequestRules.NormalizePhone(input));

    [Theory]
    [InlineData("ana@correo.com", true)]
    [InlineData("a.b+c@sub.dominio.do", true)]
    [InlineData("ana@correo", false)]
    [InlineData("ana correo@x.com", false)]
    [InlineData("@correo.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Emails_have_the_usual_shape(string? input, bool valid) => Assert.Equal(valid, RepairRequestRules.IsValidEmail(input));

    [Fact]
    public void The_order_number_shows_four_digits()
    {
        Assert.Equal("0001", RepairRequestRules.FormatNumber(1));
        Assert.Equal("0123", RepairRequestRules.FormatNumber(123));
        Assert.Equal("12345", RepairRequestRules.FormatNumber(12345));
    }

    [Fact]
    public void Names_lose_extra_spaces() => Assert.Equal("Ana Pérez", RepairRequestRules.Clean("  Ana   Pérez "));
}

/// <summary>028.7, CAP-05 y CAP-06: la cantidad de apartamentos del edificio.</summary>
public class ApartmentCountRulesTests
{
    private static RepairRequestInput Valid(PropertyType type, int? count) => new(false, null, [RepairSymptom.NoRing], null, type, "Calle 1 #2", "Santo Domingo Este", 18.48, -69.83,
        "Ana Pérez", "809 555 0100", "ana@correo.com", PaymentMethod.Cash, true, 0, count);

    [Theory]
    [InlineData(1)]
    [InlineData(24)]
    [InlineData(999)]
    public void CAP_05_a_building_accepts_a_count_from_1_to_999(int count) => Assert.Empty(RepairRequestRules.InvalidFields(Valid(PropertyType.Building, count)));

    [Fact]
    public void CAP_06_a_building_without_a_count_is_valid() => Assert.Empty(RepairRequestRules.InvalidFields(Valid(PropertyType.Building, null)));

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(1000)]
    [InlineData(9999)]
    public void CAP_05_zero_negative_or_above_999_is_not_valid(int count) => Assert.Equal(["apartmentCount"], RepairRequestRules.InvalidFields(Valid(PropertyType.Building, count)));

    [Theory]
    [InlineData(PropertyType.House)]
    [InlineData(PropertyType.Apartment)]
    public void CAP_05_a_house_or_an_apartment_cannot_have_a_count(PropertyType type) => Assert.Equal(["apartmentCount"], RepairRequestRules.InvalidFields(Valid(type, 10)));

    [Fact]
    public void CAP_05_a_house_without_a_count_is_valid() => Assert.Empty(RepairRequestRules.InvalidFields(Valid(PropertyType.House, null)));
}
