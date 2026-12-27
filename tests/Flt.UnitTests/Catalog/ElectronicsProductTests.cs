using Flt.Domain;
using Flt.Domain.Catalog;

namespace Flt.UnitTests.Catalog;

/// <summary>TIE-06: un electrónico es Nuevo o Usado y un usado no se guarda sin describir su condición.</summary>
public class ElectronicsProductTests
{
    private static ProductInput Valid(ProductUsage? usage = ProductUsage.New, string? condition = null) => new(
        Area.Electronics, "Laptop de prueba", "X1", ProductCategory.Laptop, null, 32000m, 1, 0, true, "Descripción corta", null, [], usage, condition);

    [Fact]
    public void TIE_10_an_electronic_keeps_its_typed_brand_trimmed()
    {
        var product = Product.Create(Valid() with { BrandName = "  Marca  Ficticia " }, DateTime.UtcNow);

        Assert.Equal("Marca Ficticia", product.BrandName);
        Assert.Null(product.BrandId);
    }

    [Fact]
    public void TIE_10_the_brand_has_up_to_50_letters_and_no_settings_brand_id()
    {
        Assert.Empty(Product.Validate(Valid() with { BrandName = new string('m', 50) }));
        Assert.Equal(["brandName"], Product.Validate(Valid() with { BrandName = new string('m', 51) }));
        Assert.Equal(["brandId"], Product.Validate(Valid() with { BrandId = Guid.NewGuid() }));
    }

    [Fact]
    public void TIE_10_intercom_rejects_a_typed_brand()
        => Assert.Equal(["brandName"], Product.Validate(new ProductInput(
            Area.Intercom, "Videoportero", null, ProductCategory.VideoIntercom, null, 6500m, 1, 60, true, null, null, [], null, null, "Marca")));

    [Fact]
    public void TIE_06_a_new_electronic_without_condition_is_valid()
        => Assert.Empty(Product.Validate(Valid()));

    [Fact]
    public void TIE_06_an_electronic_without_usage_is_not_valid()
        => Assert.Equal(["usage"], Product.Validate(Valid(usage: null)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    public void TIE_06_a_used_electronic_needs_a_condition_even_when_inactive(string? condition)
    {
        Assert.Equal(["condition"], Product.Validate(Valid(ProductUsage.Used, condition)));
        Assert.Equal(["condition"], Product.Validate(Valid(ProductUsage.Used, condition) with { IsActive = false }));
    }

    [Fact]
    public void TIE_06_a_used_electronic_with_a_condition_is_valid_and_keeps_it_trimmed()
    {
        var product = Product.Create(Valid(ProductUsage.Used, "  Batería al 80 %  "), DateTime.UtcNow);

        Assert.Equal(ProductUsage.Used, product.Usage);
        Assert.Equal("Batería al 80 %", product.Condition);
    }

    [Fact]
    public void TIE_06_a_new_electronic_cannot_carry_a_condition()
        => Assert.Equal(["condition"], Product.Validate(Valid(ProductUsage.New, "Sin uso")));

    [Fact]
    public void TIE_06_the_condition_has_a_limit()
        => Assert.Contains("condition", Product.Validate(Valid(ProductUsage.Used, new string('c', Product.MaxConditionLength + 1))));

    [Fact]
    public void An_electronic_has_no_install_minutes_and_only_electronics_categories()
    {
        Assert.Equal(["installMinutes"], Product.Validate(Valid() with { InstallMinutes = 30 }));
        Assert.Equal(["category"], Product.Validate(Valid() with { Category = ProductCategory.VideoIntercom }));
        Assert.Empty(Product.Validate(Valid() with { Category = null }));
    }

    [Fact]
    public void Intercom_cannot_use_electronics_categories()
        => Assert.Contains("category", Product.Validate(Valid() with { Area = Area.Intercom, Category = ProductCategory.Laptop, Usage = null, InstallMinutes = 30 }));

    [Theory]
    [InlineData(ProductCategory.Mobile, "Móviles")]
    [InlineData(ProductCategory.Laptop, "Laptops")]
    [InlineData(ProductCategory.Console, "Consolas")]
    [InlineData(ProductCategory.Accessory, "Accesorios")]
    public void Each_electronics_category_has_its_name_from_the_design(ProductCategory category, string name)
        => Assert.Equal(name, Product.CategoryName(category));

    [Fact]
    public void An_active_electronic_is_public_and_not_an_intercom_one()
    {
        var product = Product.Create(Valid(), DateTime.UtcNow);

        Assert.True(product.IsPublicElectronics);
        Assert.False(product.IsPublicIntercom);
        Assert.False(Product.Create(Valid() with { IsActive = false }, DateTime.UtcNow).IsPublicElectronics);
    }
}
