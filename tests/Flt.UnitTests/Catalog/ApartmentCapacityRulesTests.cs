using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;

namespace Flt.UnitTests.Catalog;

/// <summary>028.7, CAP-01: la capacidad en apartamentos de una central (1 a 999, solo intercomunicación, vacía por omisión).</summary>
public class ApartmentCapacityRulesTests
{
    private static ProductInput Valid(Area area = Area.Intercom, int? capacity = null) => new(
        area, "Central de prueba", "C-1", area == Area.Intercom ? ProductCategory.AudioIntercom : null, null, 6500m, 8, area == Area.Intercom ? 60 : 0, true,
        null, null, [PropertyType.Building], area == Area.Intercom ? null : ProductUsage.New, null, null, capacity);

    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(999)]
    public void CAP_01_a_capacity_from_1_to_999_is_valid_and_kept(int capacity)
    {
        Assert.Empty(Product.Validate(Valid(capacity: capacity)));
        Assert.Equal(capacity, Product.Create(Valid(capacity: capacity), DateTime.UtcNow).ApartmentCapacity);
    }

    [Fact]
    public void CAP_01_without_a_capacity_the_product_is_not_a_central() => Assert.Null(Product.Create(Valid(), DateTime.UtcNow).ApartmentCapacity);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000)]
    [InlineData(9999)]
    public void CAP_01_zero_negative_or_above_999_is_not_valid(int capacity)
        => Assert.Equal(["apartmentCapacity"], Product.Validate(Valid(capacity: capacity)));

    [Fact]
    public void CAP_01_an_electronic_product_cannot_have_a_capacity()
        => Assert.Equal(["apartmentCapacity"], Product.Validate(Valid(Area.Electronics, 10)));

    [Fact]
    public void CAP_02_the_capacity_can_be_changed_and_removed()
    {
        var product = Product.Create(Valid(capacity: 20), DateTime.UtcNow);

        product.Update(Valid(capacity: 60));
        Assert.Equal(60, product.ApartmentCapacity);

        product.Update(Valid());
        Assert.Null(product.ApartmentCapacity);
    }
}
