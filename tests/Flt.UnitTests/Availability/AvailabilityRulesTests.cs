using Flt.Domain;
using Flt.Domain.Availability;

namespace Flt.UnitTests.Availability;

/// <summary>DIS-01, DIS-02 y DIS-04: las reglas de la disponibilidad.</summary>
public class AvailabilityRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 22); // martes

    private static (TimeOnly, TimeOnly) B(string start, string end) => (TimeOnly.Parse(start), TimeOnly.Parse(end));

    [Fact]
    public void The_window_is_today_and_the_13_days_after_it()
    {
        var window = AvailabilityRules.Window(Today);

        Assert.Equal(14, window.Count);
        Assert.Equal(Today, window[0]);
        Assert.Equal(new DateOnly(2027, 1, 4), window[^1]);
        Assert.Equal(AvailabilityRules.LastDay(Today), window[^1]);
        Assert.Equal(window.Order(), window);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(13, true)]
    [InlineData(14, false)]
    [InlineData(-1, false)]
    [InlineData(100, false)]
    public void Only_today_and_the_next_13_days_are_in_the_window(int offset, bool expected)
        => Assert.Equal(expected, AvailabilityRules.IsInWindow(Today.AddDays(offset), Today));

    [Fact]
    public void Several_blocks_in_a_day_are_fine_and_so_are_none()
    {
        Assert.Equal(BlockProblem.None, AvailabilityRules.CheckBlocks([B("08:00", "12:00"), B("13:00", "17:00")]));
        Assert.Equal(BlockProblem.None, AvailabilityRules.CheckBlocks([]));
    }

    [Fact]
    public void Blocks_that_overlap_are_rejected_in_any_order()
    {
        Assert.Equal(BlockProblem.Overlap, AvailabilityRules.CheckBlocks([B("08:00", "12:00"), B("11:00", "15:00")]));
        Assert.Equal(BlockProblem.Overlap, AvailabilityRules.CheckBlocks([B("11:00", "15:00"), B("08:00", "12:00")]));
        Assert.Equal(BlockProblem.Overlap, AvailabilityRules.CheckBlocks([B("08:00", "17:00"), B("10:00", "11:00")])); // uno dentro del otro
        Assert.Equal(BlockProblem.Overlap, AvailabilityRules.CheckBlocks([B("08:00", "10:00"), B("08:00", "10:00")]));
    }

    [Fact]
    public void A_block_that_starts_when_the_other_ends_is_not_an_overlap()
        => Assert.Equal(BlockProblem.None, AvailabilityRules.CheckBlocks([B("08:00", "12:00"), B("12:00", "17:00")]));

    [Theory]
    [InlineData("12:00", "12:00")]
    [InlineData("12:00", "08:00")]
    [InlineData("15:00", "03:00")]
    public void The_end_must_be_after_the_start(string start, string end)
        => Assert.Equal(BlockProblem.EndNotAfterStart, AvailabilityRules.CheckBlocks([B(start, end)]));

    [Fact]
    public void An_end_not_after_the_start_is_reported_before_an_overlap()
        => Assert.Equal(BlockProblem.EndNotAfterStart, AvailabilityRules.CheckBlocks([B("08:00", "12:00"), B("11:00", "11:00")]));

    [Fact]
    public void A_range_without_sundays_from_monday_28_to_monday_4_has_7_days()
    {
        var days = AvailabilityRules.DatesInRange(new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 4),
            [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday]);

        Assert.Equal(7, days.Count);
        Assert.DoesNotContain(new DateOnly(2027, 1, 3), days); // el domingo queda fuera
        Assert.Equal(new DateOnly(2026, 12, 28), days[0]);
        Assert.Equal(new DateOnly(2027, 1, 4), days[^1]);
    }

    [Fact]
    public void A_range_of_one_day_and_no_matching_day_work()
    {
        Assert.Equal([Today], AvailabilityRules.DatesInRange(Today, Today, [DayOfWeek.Tuesday]));
        Assert.Empty(AvailabilityRules.DatesInRange(Today, Today, [DayOfWeek.Sunday]));
        Assert.Empty(AvailabilityRules.DatesInRange(Today, Today, []));
    }

    [Fact]
    public void A_range_that_runs_backwards_has_no_days()
        => Assert.Empty(AvailabilityRules.DatesInRange(Today.AddDays(3), Today, [DayOfWeek.Tuesday]));

    [Fact]
    public void Blocks_come_back_sorted_by_start()
        => Assert.Equal([B("08:00", "09:00"), B("13:00", "14:00")], AvailabilityRules.Sorted([B("13:00", "14:00"), B("08:00", "09:00")]));

    [Fact]
    public void A_block_is_created_for_its_area_and_day_and_a_bad_end_throws()
    {
        var block = AvailabilityBlock.Create(Area.Intercom, Today, TimeOnly.Parse("08:00"), TimeOnly.Parse("12:00"));

        Assert.Equal((Area.Intercom, Today, TimeOnly.Parse("08:00"), TimeOnly.Parse("12:00")), (block.Area, block.Date, block.Start, block.End));
        Assert.NotEqual(Guid.Empty, block.Id);
        Assert.Throws<ArgumentException>(() => AvailabilityBlock.Create(Area.Intercom, Today, TimeOnly.Parse("12:00"), TimeOnly.Parse("08:00")));
    }
}
