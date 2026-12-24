using Flt.Domain.Orders;
using Flt.Domain.Pickup;

namespace Flt.UnitTests.Orders;

public class StoreOrderRulesTests
{
    private static readonly DateTime Pickup = new(2026, 3, 12, 15, 0, 0, DateTimeKind.Utc);

    private static StoreOrderInput Valid(Func<StoreOrderInput, StoreOrderInput>? change = null)
    {
        var input = new StoreOrderInput("Ana Pérez", "809 555 0100", "ana@correo.com", PaymentMethod.Cash, true);
        return change is null ? input : change(input);
    }

    [Fact]
    public void A_complete_order_has_no_invalid_fields() => Assert.Empty(StoreOrderRules.InvalidFields(Valid()));

    [Fact]
    public void Every_missing_or_wrong_field_is_named_in_the_order_of_the_screen()
        => Assert.Equal(["name", "phone", "email", "paymentMethod", "acceptedTerms"], StoreOrderRules.InvalidFields(new StoreOrderInput(" ", "123", "correo", null, false)));

    [Fact]
    public void REP_08_the_email_is_optional_in_a_store_order()
    {
        Assert.Empty(StoreOrderRules.InvalidFields(Valid(i => i with { Email = null })));
        Assert.Empty(StoreOrderRules.InvalidFields(Valid(i => i with { Email = "" })));
        Assert.Equal(["email"], StoreOrderRules.InvalidFields(Valid(i => i with { Email = "correo" })));
        Assert.Equal(["phone"], StoreOrderRules.InvalidFields(Valid(i => i with { Phone = null, Email = null })));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(10, true)]
    [InlineData(0, false)]
    [InlineData(11, false)]
    [InlineData(-1, false)]
    public void A_line_has_from_1_to_10_units(int quantity, bool expected) => Assert.Equal(expected, StoreOrderRules.IsValidQuantity(quantity));

    [Fact]
    public void The_total_is_the_sum_of_the_lines_at_the_price_of_the_moment_with_no_visit_or_distance()
        => Assert.Equal(2 * 18500m + 1250.50m, StoreOrderRules.Total([(2, 18500m), (1, 1250.50m)]));

    [Fact]
    public void The_release_is_48_hours_after_the_pickup_hour() => Assert.Equal(Pickup.AddHours(48), StoreOrderRules.ReleaseAt(Pickup));

    [Theory]
    [InlineData(47, 59, 59, false)]
    [InlineData(48, 0, 0, true)]
    [InlineData(48, 0, 1, true)]
    [InlineData(0, 0, 0, false)]
    [InlineData(-5, 0, 0, false)]
    public void TIE_07_a_pending_order_is_released_exactly_at_48_hours_and_not_a_second_before(int hours, int minutes, int seconds, bool due)
        => Assert.Equal(due, StoreOrderRules.IsDueForRelease(OrderType.Store, OrderStatus.Pending, Pickup, Pickup.AddHours(hours).AddMinutes(minutes).AddSeconds(seconds)));

    [Theory]
    [InlineData(OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Closed)]
    [InlineData(OrderStatus.Confirmed)]
    public void TIE_07_an_order_that_is_not_pending_is_never_released(OrderStatus status)
        => Assert.False(StoreOrderRules.IsDueForRelease(OrderType.Store, status, Pickup, Pickup.AddDays(30)));

    [Theory]
    [InlineData(OrderType.Repair)]
    [InlineData(OrderType.Equipment)]
    public void TIE_07_only_store_orders_are_released(OrderType type)
        => Assert.False(StoreOrderRules.IsDueForRelease(type, OrderStatus.Pending, Pickup, Pickup.AddDays(30)));

    [Fact]
    public void An_order_without_a_pickup_hour_is_never_released() => Assert.False(StoreOrderRules.IsDueForRelease(OrderType.Store, OrderStatus.Pending, null, Pickup.AddDays(30)));

    [Theory]
    [InlineData(6, 0, 0, true)]
    [InlineData(5, 59, 59, false)]
    [InlineData(24, 0, 0, true)]
    [InlineData(0, 0, 0, false)]
    public void The_customer_cancels_up_to_6_hours_before_the_pickup(int hours, int minutes, int seconds, bool allowed)
        => Assert.Equal(allowed, StoreOrderRules.CanBeCancelledByCustomer(OrderStatus.Pending, Pickup, Pickup.AddHours(-hours).AddMinutes(-minutes).AddSeconds(-seconds)));

    [Fact]
    public void A_cancelled_order_cannot_be_cancelled_again_by_the_customer()
        => Assert.False(StoreOrderRules.CanBeCancelledByCustomer(OrderStatus.Cancelled, Pickup, Pickup.AddDays(-3)));

    private static Order NewStoreOrder() => Order.CreateStore(Guid.NewGuid(), 1, OrderChannel.Web, Guid.NewGuid(), Guid.NewGuid(), Pickup, 18500m, PaymentMethod.Cash, "1", "codigo", Pickup.AddDays(-2));

    [Fact]
    public void A_store_order_is_born_pending_with_no_address_and_a_release_time_48_hours_after_the_pickup()
    {
        var order = NewStoreOrder();

        Assert.Equal((OrderType.Store, OrderStatus.Pending, true), (order.Type, order.Status, order.IsStore));
        Assert.Equal(("", "", 0d, 0d), (order.Address, order.City, order.Latitude, order.Longitude));
        Assert.Null(order.DistanceKm);
        Assert.Equal(Pickup.AddHours(48), order.ReleaseAtUtc);
    }

    [Fact]
    public void Changing_the_pickup_restarts_the_48_hours()
    {
        var order = NewStoreOrder();
        var point = Guid.NewGuid();
        var later = Pickup.AddDays(1);

        order.ChangePickup(point, later);

        Assert.Equal((point, later, later.AddHours(48)), (order.PickupPointId, order.PickupAtUtc, order.ReleaseAtUtc));
    }

    [Fact]
    public void The_pickup_of_a_cancelled_order_or_of_another_type_cannot_change()
    {
        var cancelled = NewStoreOrder();
        cancelled.Cancel(Pickup);
        var repair = Order.CreateRepair(Guid.NewGuid(), 2, OrderChannel.Web, Guid.NewGuid(), "x", "y", null, 18, -69, null, null, null, null, PaymentMethod.Cash, "1", "c2", Pickup);

        Assert.Throws<InvalidOperationException>(() => cancelled.ChangePickup(Guid.NewGuid(), Pickup));
        Assert.Throws<InvalidOperationException>(() => repair.ChangePickup(Guid.NewGuid(), Pickup));
    }

    [Fact]
    public void Cancelling_a_pending_store_order_closes_it_and_starts_the_60_days()
    {
        var order = NewStoreOrder();
        order.Cancel(Pickup);
        Assert.Equal((OrderStatus.Cancelled, (DateTime?)Pickup), (order.Status, order.ClosedAtUtc));
    }

    [Theory]
    [InlineData("2026-03-11", "10:00", "", 10 * 60)]
    [InlineData(" 2026-03-11 ", " 08:00 ", "", 8 * 60)]
    [InlineData("11/03/2026", "10:00", "date", 0)]
    [InlineData(null, "10:00", "date", 0)]
    [InlineData("2026-03-11", "10:30", "start", 0)]
    [InlineData("2026-03-11", "10", "start", 0)]
    [InlineData("2026-03-11", null, "start", 0)]
    [InlineData("nada", "nada", "date,start", 0)]
    public void The_pickup_day_and_hour_are_read_and_only_whole_hours_are_valid(string? date, string? start, string badFields, int minute)
    {
        var bad = PickupRules.ParseSlot(date, start, out var day, out var parsedMinute);

        Assert.Equal(badFields, string.Join(",", bad));
        if (badFields.Length == 0) Assert.Equal((new DateOnly(2026, 3, 11), minute), (day, parsedMinute));
    }
}
