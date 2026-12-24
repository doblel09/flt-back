using Flt.Domain;
using Flt.Domain.Availability;
using Flt.Domain.Pickup;

namespace Flt.UnitTests.Pickup;

/// <summary>TIE-01 y DIS-03: las reglas de los puntos de recogida, sus horas y su cupo.</summary>
public class PickupRulesTests
{
    private static (TimeOnly, TimeOnly) B(string start, string end) => (TimeOnly.Parse(start), TimeOnly.Parse(end));

    [Fact]
    public void Every_whole_hour_inside_a_block_is_offered()
        => Assert.Equal([480, 540, 600, 660], PickupRules.HourStarts([B("08:00", "12:00")]));

    [Fact]
    public void A_block_that_does_not_start_or_end_on_the_hour_only_gives_the_whole_hours_inside_it()
        => Assert.Equal([540, 600], PickupRules.HourStarts([B("08:30", "11:30")]));

    [Fact]
    public void A_block_shorter_than_an_hour_gives_nothing()
        => Assert.Empty(PickupRules.HourStarts([B("08:00", "08:45"), B("09:30", "10:20")]));

    [Fact]
    public void Touching_blocks_do_not_repeat_hours_and_the_result_is_in_order()
        => Assert.Equal([480, 540, 780, 840], PickupRules.HourStarts([B("13:00", "15:00"), B("08:00", "09:00"), B("09:00", "10:00")]));

    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, false)]
    [InlineData(2, 3, false)]
    [InlineData(1, 1, false)]
    public void There_is_room_only_while_what_is_taken_is_under_the_capacity(int capacity, int taken, bool room)
        => Assert.Equal(room, PickupRules.HasRoom(capacity, taken));

    // --- el punto -------------------------------------------------------------------------------------

    [Fact]
    public void A_valid_point_is_created_active_and_trimmed()
    {
        var point = PickupPoint.Create("  Punto de prueba ", " Calle Ficticia 1 ", 3, 18.4861, -69.8312);

        Assert.Equal("Punto de prueba", point.Name);
        Assert.Equal("Calle Ficticia 1", point.Address);
        Assert.Equal(3, point.HourlyCapacity);
        Assert.True(point.IsActive);
        Assert.Equal((18.4861, -69.8312), (point.Latitude, point.Longitude));
    }

    [Theory]
    [InlineData(null, "Calle 1", 1, "name")]
    [InlineData("  ", "Calle 1", 1, "name")]
    [InlineData("Punto", "", 1, "address")]
    [InlineData("Punto", null, 1, "address")]
    [InlineData("Punto", "Calle 1", 0, "hourlyCapacity")]
    [InlineData("Punto", "Calle 1", -2, "hourlyCapacity")]
    [InlineData("Punto", "Calle 1", null, "hourlyCapacity")]
    public void Name_address_and_a_capacity_of_at_least_one_are_required(string? name, string? address, int? capacity, string field)
    {
        Assert.Contains(field, PickupPoint.Validate(name, address, capacity, 18.4, -69.8));
        if (name is not null && address is not null && capacity is not null)
            Assert.Throws<ArgumentException>(() => PickupPoint.Create(name, address, capacity.Value, 18.4, -69.8));
    }

    [Fact]
    public void Texts_over_the_limit_are_invalid()
    {
        Assert.Contains("name", PickupPoint.Validate(new string('a', PickupPoint.MaxNameLength + 1), "Calle 1", 1, 18.4, -69.8));
        Assert.Contains("address", PickupPoint.Validate("Punto", new string('a', PickupPoint.MaxAddressLength + 1), 1, 18.4, -69.8));
        Assert.Empty(PickupPoint.Validate(new string('a', PickupPoint.MaxNameLength), new string('a', PickupPoint.MaxAddressLength), 1, 18.4, -69.8));
    }

    [Theory]
    [InlineData(null, -69.8, "latitude")]
    [InlineData(18.4, null, "longitude")]
    [InlineData(90.1, -69.8, "latitude")]
    [InlineData(-90.1, -69.8, "latitude")]
    [InlineData(18.4, 180.1, "longitude")]
    [InlineData(18.4, -180.1, "longitude")]
    [InlineData(double.NaN, -69.8, "latitude")]
    public void TIE_08_the_location_is_required_and_inside_its_range(double? latitude, double? longitude, string field)
    {
        Assert.Equal([field], PickupPoint.Validate("Punto", "Calle 1", 1, latitude, longitude));
    }

    [Theory]
    [InlineData(90, 180)]
    [InlineData(-90, -180)]
    public void TIE_08_the_edges_of_the_range_are_valid(double latitude, double longitude)
        => Assert.Empty(PickupPoint.Validate("Punto", "Calle 1", 1, latitude, longitude));

    // --- las recogidas ---------------------------------------------------------------------------------

    private static readonly DateTime Now = new(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = new(2026, 3, 11, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_confirmed_booking_takes_a_place_until_it_is_released()
    {
        var booking = PickupBooking.Confirmed(Guid.NewGuid(), Start, null, Now);
        Assert.True(booking.OccupiesAt(Now.AddDays(30)));

        booking.Release();
        Assert.False(booking.OccupiesAt(Now));
    }

    [Fact]
    public void A_held_booking_takes_a_place_only_until_it_expires()
    {
        var booking = PickupBooking.Hold(Guid.NewGuid(), Start, Now.AddMinutes(15), Now);

        Assert.True(booking.OccupiesAt(Now.AddMinutes(14)));
        Assert.False(booking.OccupiesAt(Now.AddMinutes(15)));
        Assert.False(booking.OccupiesAt(Now.AddHours(1)));
    }

    [Fact]
    public void Confirming_a_held_booking_makes_it_permanent_and_keeps_the_order()
    {
        var booking = PickupBooking.Hold(Guid.NewGuid(), Start, Now.AddMinutes(15), Now);
        var order = Guid.NewGuid();

        booking.Confirm(order);

        Assert.Equal(PickupBookingStatus.Confirmed, booking.Status);
        Assert.Equal(order, booking.OrderId);
        Assert.True(booking.OccupiesAt(Now.AddDays(1)));
    }

    // --- el bloque de disponibilidad -------------------------------------------------------------------

    [Fact]
    public void Electronics_blocks_need_a_point_and_intercom_blocks_cannot_have_one()
    {
        var date = new DateOnly(2026, 3, 11);
        var point = Guid.NewGuid();

        Assert.Equal(point, AvailabilityBlock.Create(Area.Electronics, date, TimeOnly.Parse("08:00"), TimeOnly.Parse("12:00"), point).PickupPointId);
        Assert.Null(AvailabilityBlock.Create(Area.Intercom, date, TimeOnly.Parse("08:00"), TimeOnly.Parse("12:00")).PickupPointId);
        Assert.Throws<ArgumentException>(() => AvailabilityBlock.Create(Area.Electronics, date, TimeOnly.Parse("08:00"), TimeOnly.Parse("12:00")));
        Assert.Throws<ArgumentException>(() => AvailabilityBlock.Create(Area.Intercom, date, TimeOnly.Parse("08:00"), TimeOnly.Parse("12:00"), point));
    }
}
