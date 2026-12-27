using Flt.Domain;
using Flt.Domain.Catalog;
using Flt.Domain.Invoices;

namespace Flt.UnitTests.Invoices;

/// <summary>FAC-02: una factura no mezcla tipos. Qué producto del catálogo entra en qué factura.</summary>
public class InvoiceProductRulesTests
{
    private static Product Make(Area area, ProductCategory? category, bool active = true) => Product.Create(new ProductInput(
        area, "Producto de prueba", null, category, null, 1500m, 5, area == Area.Intercom ? 30 : 0, active, null, null, [], area == Area.Intercom ? null : ProductUsage.New, null), DateTime.UtcNow);

    [Theory]
    [InlineData(ProductCategory.SparePart, InvoiceType.Repair, true)]
    [InlineData(ProductCategory.VideoIntercom, InvoiceType.Repair, false)]
    [InlineData(ProductCategory.AudioIntercom, InvoiceType.Repair, false)]
    [InlineData(ProductCategory.AccessControl, InvoiceType.Repair, false)]
    [InlineData(ProductCategory.SparePart, InvoiceType.NewEquipment, false)]
    [InlineData(ProductCategory.VideoIntercom, InvoiceType.NewEquipment, true)]
    [InlineData(ProductCategory.AudioIntercom, InvoiceType.NewEquipment, true)]
    [InlineData(ProductCategory.AccessControl, InvoiceType.NewEquipment, true)]
    [InlineData(ProductCategory.VideoIntercom, InvoiceType.Electronics, false)]
    [InlineData(ProductCategory.SparePart, InvoiceType.Electronics, false)]
    public void An_intercom_product_goes_only_in_its_own_type(ProductCategory category, InvoiceType type, bool accepted)
        => Assert.Equal(accepted, InvoiceProductRules.Accepts(type, Make(Area.Intercom, category)));

    [Theory]
    [InlineData(InvoiceType.Electronics, true)]
    [InlineData(InvoiceType.Repair, false)]
    [InlineData(InvoiceType.NewEquipment, false)]
    public void An_electronics_product_goes_only_in_electronics(InvoiceType type, bool accepted)
        => Assert.Equal(accepted, InvoiceProductRules.Accepts(type, Make(Area.Electronics, null)));

    [Fact]
    public void An_inactive_product_is_never_accepted()
    {
        Assert.False(InvoiceProductRules.Accepts(InvoiceType.Electronics, Make(Area.Electronics, null, active: false)));
        Assert.False(InvoiceProductRules.Accepts(InvoiceType.Repair, Make(Area.Intercom, ProductCategory.SparePart, active: false)));
    }

    [Theory]
    [InlineData(InvoiceType.Repair, Area.Intercom)]
    [InlineData(InvoiceType.NewEquipment, Area.Intercom)]
    [InlineData(InvoiceType.Electronics, Area.Electronics)]
    public void Each_type_belongs_to_one_area(InvoiceType type, Area area) => Assert.Equal(area, InvoiceProductRules.AreaOf(type));

    [Fact]
    public void A_spare_part_is_not_in_the_public_catalog_and_has_a_name()
    {
        Assert.False(Make(Area.Intercom, ProductCategory.SparePart).IsPublicIntercom);
        Assert.True(Make(Area.Intercom, ProductCategory.VideoIntercom).IsPublicIntercom);
        Assert.Equal("Repuestos", Product.CategoryName(ProductCategory.SparePart));
    }

    [Fact]
    public void FAC_08_a_line_from_the_catalog_keeps_its_product_and_a_blank_one_does_not()
    {
        var product = Guid.NewGuid();
        var catalog = InvoiceLine.CreateFromProduct(Guid.NewGuid(), 0, product, "Fuente 12V", 2, 450m);
        var blank = InvoiceLine.Create(Guid.NewGuid(), 1, "Mano de obra", 1, 1000m);

        Assert.Equal(product, catalog.ProductId);
        Assert.Equal(900m, catalog.Total);
        Assert.Null(blank.ProductId);
    }

    [Fact]
    public void FAC_08_a_new_draft_has_not_deducted_the_inventory_and_it_is_marked_once()
    {
        var invoice = Invoice.CreateDraft(Guid.NewGuid(), InvoiceType.Electronics, null, DateTime.UtcNow);
        Assert.False(invoice.InventoryDeducted);

        invoice.MarkInventoryDeducted();

        Assert.True(invoice.InventoryDeducted);
        Assert.Throws<InvalidOperationException>(invoice.MarkInventoryDeducted);
    }
}
