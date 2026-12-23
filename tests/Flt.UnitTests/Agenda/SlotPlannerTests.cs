using Flt.Domain;
using Flt.Domain.Agenda;

namespace Flt.UnitTests.Agenda;

public class SlotPlannerTests
{
    private static int M(int h, int m = 0) => h * 60 + m;
    private static readonly (int, int)[] Workday = [(M(8), M(17))];

    [Fact]
    public void CIT_01_a_free_day_offers_every_30_minutes_while_the_hour_fits_the_block()
    {
        var slots = SlotPlanner.Plan([(M(8), M(10))], [], 15);

        Assert.Equal([M(8), M(8, 30), M(9)], slots);
    }

    [Fact]
    public void CIT_01_several_blocks_offer_only_inside_them()
    {
        var slots = SlotPlanner.Plan([(M(8), M(9)), (M(13), M(14, 30))], [], 15);

        Assert.Equal([M(8), M(13), M(13, 30)], slots);
    }

    [Fact]
    public void CIT_01_a_block_that_starts_off_the_grid_offers_from_the_next_half_hour()
        => Assert.Equal([M(8, 30), M(9)], SlotPlanner.Plan([(M(8, 10), M(10))], [], 15));

    [Fact]
    public void CIT_01_a_closed_day_offers_nothing()
        => Assert.Empty(SlotPlanner.Plan([], [], 15));

    [Fact]
    public void CIT_01_nothing_before_the_earliest_minute()
        => Assert.Equal([M(10, 30), M(11)], SlotPlanner.Plan([(M(8), M(12))], [], 15, earliestMinute: M(10, 10)));

    [Fact]
    public void CIT_02_after_a_9_to_10_visit_and_35_minutes_of_travel_the_first_hour_is_11()
    {
        var slots = SlotPlanner.Plan(Workday, [new BusyVisit(M(9), M(10), 35)], 15);

        // 10:00 + 35 + 15 = 10:50 → la primera hora en la cuadrícula es 11:00.
        Assert.Contains(M(11), slots);
        Assert.DoesNotContain(M(10, 30), slots);
        Assert.DoesNotContain(M(10), slots);
    }

    [Fact]
    public void CIT_02_before_a_visit_at_2_pm_with_a_60_minute_service_and_35_minutes_of_travel_the_last_hour_is_12()
    {
        var slots = SlotPlanner.Plan(Workday, [new BusyVisit(M(14), M(15), 35)], 15);

        // 12:00 + 60 + 35 + 15 = 14:50 no cabe... 12:00 + 60 = 13:00; 13:00 + 50 = 13:50 ≤ 14:00 sí cabe; 12:30 → 14:20 no.
        Assert.Contains(M(12), slots);
        Assert.DoesNotContain(M(12, 30), slots);
        Assert.DoesNotContain(M(13), slots);
    }

    [Fact]
    public void CIT_02_the_travel_is_kept_on_both_sides_of_a_visit()
    {
        var slots = SlotPlanner.Plan([(M(8), M(17))], [new BusyVisit(M(12), M(13), 35)], 15);

        Assert.Contains(M(10), slots);          // termina 11:00 + 50 = 11:50 ≤ 12:00
        Assert.DoesNotContain(M(10, 30), slots);
        Assert.DoesNotContain(M(12), slots);    // choca
        Assert.DoesNotContain(M(13, 30), slots); // 13:00 + 50 = 13:50 > 13:30
        Assert.Contains(M(14), slots);
    }

    [Fact]
    public void CIT_02_the_travel_depends_on_how_far_each_visit_is()
    {
        var near = SlotPlanner.Plan(Workday, [new BusyVisit(M(9), M(10), 5)], 15);
        var far = SlotPlanner.Plan(Workday, [new BusyVisit(M(9), M(10), 60)], 15);

        Assert.Contains(M(10, 30), near);   // 10:00 + 20 = 10:20
        Assert.DoesNotContain(M(11), far);  // 10:00 + 75 = 11:15
        Assert.Contains(M(11, 30), far);
    }

    [Fact]
    public void CIT_02_the_margin_is_the_one_in_settings()
    {
        Assert.Contains(M(10, 30), SlotPlanner.Plan(Workday, [new BusyVisit(M(9), M(10), 20)], 0));
        Assert.DoesNotContain(M(10, 30), SlotPlanner.Plan(Workday, [new BusyVisit(M(9), M(10), 20)], 15));
    }

    [Fact]
    public void CIT_03_the_first_visit_of_the_day_starts_at_opening_whatever_the_trip_from_the_start_point()
        => Assert.Equal(M(8), SlotPlanner.Plan(Workday, [], 15).First());

    [Fact]
    public void An_occupied_hour_is_not_offered_again_nor_any_that_overlaps_it()
    {
        var slots = SlotPlanner.Plan([(M(8), M(12))], [new BusyVisit(M(9), M(10), 0)], 0);

        Assert.Equal([M(8), M(10), M(10, 30), M(11)], slots);
    }

    [Fact]
    public void Two_visits_that_fit_exactly_with_no_travel_and_no_margin_are_allowed()
        => Assert.Contains(M(10), SlotPlanner.Plan(Workday, [new BusyVisit(M(9), M(10), 0)], 0));

    [Fact]
    public void An_appointment_is_pending_at_birth_occupies_its_hour_and_releases_it_when_rejected_or_cancelled()
    {
        var now = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        var a = Appointment.Create(Area.Intercom, now.AddDays(1), now.AddDays(1).AddHours(1), 18.5, -69.9, null, now);

        Assert.Equal(AppointmentStatus.Pending, a.Status);
        Assert.True(a.OccupiesSlot);
        a.Reject();
        Assert.False(a.OccupiesSlot);
        Assert.Throws<InvalidOperationException>(a.Reject);
        Assert.Throws<InvalidOperationException>(a.Cancel);

        var b = Appointment.Create(Area.Intercom, now.AddDays(1), now.AddDays(1).AddHours(1), 18.5, -69.9, null, now);
        b.Approve();
        Assert.True(b.OccupiesSlot);
        b.Cancel();
        Assert.False(b.OccupiesSlot);
        Assert.Throws<ArgumentException>(() => Appointment.Create(Area.Intercom, now, now, 0, 0, null, now));
    }

    [Fact]
    public void A_hold_lasts_10_minutes()
    {
        var now = new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        var hold = SlotHold.Create(Area.Intercom, now.AddDays(1), now.AddDays(1).AddHours(1), 0, 0, null, now);

        Assert.True(hold.IsActive(now.AddMinutes(9).AddSeconds(59)));
        Assert.False(hold.IsActive(now.AddMinutes(10)));
    }
}
