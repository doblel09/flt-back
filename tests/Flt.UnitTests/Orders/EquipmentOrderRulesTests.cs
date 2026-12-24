using Flt.Domain.Orders;

namespace Flt.UnitTests.Orders;

public class EquipmentOrderRulesTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);

    private static EquipmentOrderInput Valid(Func<EquipmentOrderInput, EquipmentOrderInput>? change = null)
    {
        var input = new EquipmentOrderInput("Calle 1", "Santo Domingo Este", 18.48, -69.83, "Ana Pérez", "809 555 0100", "ana@correo.com", PaymentMethod.Cash, true);
        return change?.Invoke(input) ?? input;
    }

    [Fact]
    public void EQU_04_the_duration_is_the_sum_of_the_installation_minutes_of_every_unit()
    {
        Assert.Equal(120, EquipmentOrderRules.InstallMinutes([new(2, 6500m, 60)]));
        Assert.Equal(210, EquipmentOrderRules.InstallMinutes([new(2, 6500m, 60), new(2, 1000m, 45)]));
        Assert.Equal(0, EquipmentOrderRules.InstallMinutes([]));
    }

    [Fact]
    public void EQU_03_the_total_is_only_the_equipment_with_no_base_fee_and_no_distance_fee()
    {
        Assert.Equal(13000m, EquipmentOrderRules.Total([new(2, 6500m, 60)]));
        Assert.Equal(13000m, EquipmentOrderRules.Subtotal([new(2, 6500m, 60)]));
        Assert.Equal(10251.5m, EquipmentOrderRules.Total([new(1, 6500m, 60), new(3, 1250.50m, 30)]));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(10, true)]
    [InlineData(0, false)]
    [InlineData(11, false)]
    [InlineData(-3, false)]
    public void EQU_02_a_line_takes_between_1_and_10_units(int quantity, bool valid)
        => Assert.Equal(valid, EquipmentOrderRules.IsValidQuantity(quantity));

    [Fact]
    public void A_complete_purchase_has_no_invalid_fields()
        => Assert.Empty(EquipmentOrderRules.InvalidFields(Valid()));

    [Fact]
    public void Every_missing_field_is_named_in_screen_order()
    {
        var input = new EquipmentOrderInput(null, null, null, null, null, null, null, null, false);

        Assert.Equal(["address", "city", "location", "name", "phone", "paymentMethod", "acceptedTerms"], EquipmentOrderRules.InvalidFields(input));
    }

    [Fact]
    public void REP_08_the_email_is_optional_in_a_purchase()
    {
        Assert.Empty(EquipmentOrderRules.InvalidFields(Valid(i => i with { Email = null })));
        Assert.Empty(EquipmentOrderRules.InvalidFields(Valid(i => i with { Email = "" })));
        Assert.Equal(["phone"], EquipmentOrderRules.InvalidFields(Valid(i => i with { Phone = "", Email = "" })));
    }

    [Fact]
    public void The_phone_the_email_and_the_terms_are_checked_like_a_repair()
    {
        Assert.Equal(["phone"], EquipmentOrderRules.InvalidFields(Valid(i => i with { Phone = "555" })));
        Assert.Equal(["email"], EquipmentOrderRules.InvalidFields(Valid(i => i with { Email = "ana" })));
        Assert.Equal(["acceptedTerms"], EquipmentOrderRules.InvalidFields(Valid(i => i with { AcceptedTerms = false })));
        Assert.Equal(["location"], EquipmentOrderRules.InvalidFields(Valid(i => i with { Latitude = 91 })));
    }

    [Fact]
    public void An_equipment_order_has_no_base_fee_and_is_not_stock_restored_yet()
    {
        var order = Order.CreateEquipment(Guid.NewGuid(), 1, OrderChannel.Web, Guid.NewGuid(), "Calle 1", "Santo Domingo Este", null, 18.48, -69.83,
            8.4m, 0m, 13000m, PaymentMethod.Cash, "1", "codigo", Now);

        Assert.Equal((OrderType.Equipment, OrderStatus.Pending, 0m, 0m, 13000m, false), (order.Type, order.Status, order.BaseFee, order.DistanceFee, order.Total, order.StockRestored));
        Assert.True(order.IsEquipment);
    }

    [Fact]
    public void An_equipment_order_without_a_measured_distance_has_no_amounts()
    {
        var order = Order.CreateEquipment(Guid.NewGuid(), 1, OrderChannel.Web, Guid.NewGuid(), "Calle 1", "Santo Domingo Este", null, 18.48, -69.83,
            null, null, null, PaymentMethod.Cash, "1", "codigo", Now);

        Assert.Equal((null, null, null, null), (order.DistanceKm, order.BaseFee, order.DistanceFee, order.Total));
    }

    [Fact]
    public void An_order_line_keeps_the_price_of_the_moment_and_computes_its_subtotal()
    {
        var line = OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), "Videoportero", 2, 6500m, 60);

        Assert.Equal((2, 6500m, 13000m, 60), (line.Quantity, line.UnitPrice, line.Subtotal, line.InstallMinutes));
    }

    [Fact]
    public void SlotPlanner_with_a_longer_duration_only_offers_starts_where_everything_fits()
    {
        var starts = Flt.Domain.Agenda.SlotPlanner.Plan([(8 * 60, 17 * 60)], [], 15, null, 120);

        Assert.Equal(8 * 60, starts.First());
        Assert.Equal(15 * 60, starts.Last());
    }
}
