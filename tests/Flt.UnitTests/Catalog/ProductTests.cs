using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;

namespace Flt.UnitTests.Catalog;

/// <summary>EQU-01 y EQU-08: las reglas del producto.</summary>
public class ProductTests
{
    private static ProductInput Valid(Area area = Area.Intercom) => new(
        area, "  Videoportero   para casa ", " KVM-100 ", area == Area.Intercom ? ProductCategory.VideoIntercom : null, null, 6500m, 8, area == Area.Intercom ? 60 : 0, true,
        "Mira quién toca.", null, [PropertyType.House], area == Area.Intercom ? null : ProductUsage.New, null);

    [Fact]
    public void A_valid_product_is_created_with_a_clean_name_and_the_chosen_property_types()
    {
        var product = Product.Create(Valid(), new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal("Videoportero para casa", product.Name);
        Assert.Equal("KVM-100", product.Model);
        Assert.Equal([PropertyType.House], product.PropertyTypes);
        Assert.True(product.IsAvailable);
        Assert.True(product.IsPublicIntercom);
    }

    [Fact]
    public void A_product_without_stock_is_sold_out_but_still_public()
    {
        var product = Product.Create(Valid() with { Stock = 0 }, DateTime.UtcNow);

        Assert.False(product.IsAvailable);
        Assert.True(product.IsPublicIntercom);
    }

    [Fact]
    public void An_inactive_product_or_one_from_electronics_is_not_in_the_intercom_catalog()
    {
        Assert.False(Product.Create(Valid() with { IsActive = false }, DateTime.UtcNow).IsPublicIntercom);
        Assert.False(Product.Create(Valid(Area.Electronics), DateTime.UtcNow).IsPublicIntercom);
    }

    [Fact]
    public void Missing_or_wrong_data_marks_each_field()
    {
        var invalid = Product.Validate(new ProductInput(Area.Intercom, " ", new string('m', 61), null, null, -1m, -2, 2000, null, null, null, [], null, null));

        Assert.Equal(new[] { "category", "installMinutes", "isActive", "model", "name", "price", "stock" }, invalid.Order());
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    public void An_active_product_needs_a_price(int price, bool active)
    {
        var invalid = Product.Validate(Valid() with { Price = price, IsActive = active });

        Assert.Equal(active, invalid.Contains("price"));
    }

    [Fact]
    public void The_price_has_at_most_two_decimals()
        => Assert.Contains("price", Product.Validate(Valid() with { Price = 10.005m }));

    [Fact]
    public void Intercom_needs_a_category_and_electronics_cannot_have_one_yet()
    {
        Assert.Contains("category", Product.Validate(Valid() with { Category = null }));
        Assert.Contains("category", Product.Validate(Valid(Area.Electronics) with { Category = ProductCategory.AccessControl }));
        Assert.Empty(Product.Validate(Valid(Area.Electronics) with { Usage = ProductUsage.Used, Condition = "Pantalla con un rayón" }));
    }

    [Fact]
    public void Intercom_has_no_usage_or_condition()
        => Assert.Contains("usage", Product.Validate(Valid() with { Usage = ProductUsage.Used }));

    [Fact]
    public void The_area_of_a_product_does_not_change()
    {
        var product = Product.Create(Valid(), DateTime.UtcNow);

        Assert.Throws<ArgumentException>(() => product.Update(Valid(Area.Electronics)));
    }

    [Fact]
    public void Updating_changes_the_data_and_repeated_property_types_count_once()
    {
        var product = Product.Create(Valid(), DateTime.UtcNow);

        product.Update(Valid() with { Name = "Otro", Price = 7000m, PropertyTypes = [PropertyType.Building, PropertyType.Building, PropertyType.House], IsActive = false });

        Assert.Equal("Otro", product.Name);
        Assert.Equal(7000m, product.Price);
        Assert.False(product.IsActive);
        Assert.Equal([PropertyType.House, PropertyType.Building], product.PropertyTypes);
    }

    [Theory]
    [InlineData(ProductCategory.VideoIntercom, "Videoporteros")]
    [InlineData(ProductCategory.AudioIntercom, "Intercoms de audio")]
    [InlineData(ProductCategory.AccessControl, "Control de acceso")]
    public void Each_category_has_its_name_from_the_design(ProductCategory category, string name)
        => Assert.Equal(name, Product.CategoryName(category));

    [Fact]
    public void The_catalog_warranty_text_is_empty_until_the_warranty_is_configured()
    {
        var warranty = Warranty.CreateEmpty(InvoiceType.NewEquipment);
        Assert.Null(warranty.BuildCatalogText());

        warranty.Update(365, null, "defectos de fábrica.", "daños por agua");

        Assert.Equal("365 días de garantía. Cubre defectos de fábrica. No cubre daños por agua.", warranty.BuildCatalogText());
    }

    private static Warranty Electronics(int? days, int? usedDays, string? coverage, string? exclusions)
    {
        var warranty = Warranty.CreateEmpty(InvoiceType.Electronics);
        warranty.Update(days, usedDays, coverage, exclusions);
        return warranty;
    }

    [Fact]
    public void GAR_03_a_new_electronic_uses_the_new_days_and_the_warranty_label()
    {
        var warranty = Electronics(30, 15, "fallas de fábrica", "golpes");

        Assert.Equal("30 días de garantía. Cubre fallas de fábrica. No cubre golpes.", warranty.BuildCatalogText(used: false));
        Assert.Equal("Garantía", warranty.CatalogLabel(used: false));
    }

    [Fact]
    public void GAR_03_a_used_electronic_with_used_days_uses_them()
    {
        var warranty = Electronics(30, 15, "fallas de fábrica", "golpes");

        Assert.Equal("15 días de garantía. Cubre fallas de fábrica. No cubre golpes.", warranty.BuildCatalogText(used: true));
        Assert.Equal("Garantía", warranty.CatalogLabel(used: true));
    }

    [Fact]
    public void GAR_03_a_used_electronic_without_used_days_shows_only_the_conditions()
    {
        var warranty = Electronics(30, null, "fallas de fábrica", "golpes");

        var text = warranty.BuildCatalogText(used: true);

        Assert.Equal("Cubre fallas de fábrica. No cubre golpes.", text);
        Assert.DoesNotContain("garantía", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("30", text);
        Assert.Equal("Condiciones", warranty.CatalogLabel(used: true));
    }

    [Fact]
    public void GAR_03_a_used_electronic_without_days_nor_conditions_has_no_text()
    {
        Assert.Null(Electronics(30, null, null, null).BuildCatalogText(used: true));
        Assert.Null(Electronics(null, 15, null, null).BuildCatalogText(used: false));
    }
}
