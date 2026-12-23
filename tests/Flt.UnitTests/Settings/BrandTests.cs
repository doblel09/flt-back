using Flt.Domain.Settings;

namespace Flt.UnitTests.Settings;

/// <summary>REP-06: las marcas de la lista del cliente.</summary>
public class BrandTests
{
    [Theory]
    [InlineData("Kocom", "Kocom")]
    [InlineData("  Golmar  ", "Golmar")]
    [InlineData("Door   Bird", "Door Bird")]
    [InlineData("\tCommax\n", "Commax")]
    public void Names_are_cleaned_of_extra_spaces(string raw, string clean)
        => Assert.Equal(clean, Brand.Clean(raw));

    [Fact]
    public void A_missing_name_cleans_to_empty()
        => Assert.Equal("", Brand.Clean(null));

    [Theory]
    [InlineData("kocom", "Kocom")]
    [InlineData("  KOCOM ", "kocom")]
    [InlineData("Door   Bird", "door bird")]
    public void Names_that_differ_only_in_case_or_spaces_are_the_same_brand(string a, string b)
        => Assert.Equal(Brand.Normalize(a), Brand.Normalize(b));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_name_is_a_problem(string? name)
        => Assert.Equal(BrandNameProblem.Empty, Brand.Check(name));

    [Fact]
    public void A_name_over_50_characters_is_a_problem_and_exactly_50_is_not()
    {
        Assert.Equal(BrandNameProblem.TooLong, Brand.Check(new string('a', 51)));
        Assert.Equal(BrandNameProblem.None, Brand.Check(new string('a', 50)));
    }

    [Theory]
    [InlineData("Otra")]
    [InlineData("otra")]
    [InlineData("  OTRA ")]
    public void Otra_is_reserved_for_the_form_and_cannot_be_a_brand(string name)
        => Assert.Equal(BrandNameProblem.Reserved, Brand.Check(name));

    [Fact]
    public void A_brand_that_only_contains_otra_inside_is_fine()
        => Assert.Equal(BrandNameProblem.None, Brand.Check("Otra Marca Mas"));

    [Fact]
    public void Creating_a_brand_cleans_the_name_and_leaves_it_active()
    {
        var brand = Brand.Create("  Door   Bird ");

        Assert.NotEqual(Guid.Empty, brand.Id);
        Assert.Equal("Door Bird", brand.Name);
        Assert.Equal("DOOR BIRD", brand.NormalizedName);
        Assert.True(brand.IsActive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Otra")]
    public void Creating_a_brand_with_a_bad_name_throws(string name)
        => Assert.Throws<ArgumentException>(() => Brand.Create(name));

    [Fact]
    public void Renaming_updates_the_normalized_name_too_and_a_bad_name_throws()
    {
        var brand = Brand.Create("Kocom");

        brand.Rename("  Kocom  Pro ");

        Assert.Equal("Kocom Pro", brand.Name);
        Assert.Equal("KOCOM PRO", brand.NormalizedName);
        Assert.Throws<ArgumentException>(() => brand.Rename("otra"));
        Assert.Equal("Kocom Pro", brand.Name);
    }

    [Fact]
    public void Removing_a_brand_only_deactivates_it()
    {
        var brand = Brand.Create("Kocom");

        brand.SetActive(false);

        Assert.False(brand.IsActive);
        brand.SetActive(true);
        Assert.True(brand.IsActive);
    }
}
