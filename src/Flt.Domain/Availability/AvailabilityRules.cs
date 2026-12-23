namespace Flt.Domain.Availability;

public enum BlockProblem { None, EndNotAfterStart, Overlap }

/// <summary>Las reglas de la disponibilidad (DIS-01, DIS-02, DIS-04), sin base de datos ni reloj.</summary>
public static class AvailabilityRules
{
    /// <summary>Hoy y los 13 días siguientes.</summary>
    public const int WindowDays = 14;

    public static DateOnly LastDay(DateOnly today) => today.AddDays(WindowDays - 1);

    public static bool IsInWindow(DateOnly date, DateOnly today) => date >= today && date <= LastDay(today);

    public static IReadOnlyList<DateOnly> Window(DateOnly today)
        => Enumerable.Range(0, WindowDays).Select(today.AddDays).ToList();

    /// <summary>Cada bloque debe terminar después de empezar y ninguno se cruza con otro (que uno empiece cuando el otro termina vale).</summary>
    public static BlockProblem CheckBlocks(IReadOnlyList<(TimeOnly Start, TimeOnly End)> blocks)
    {
        if (blocks.Any(b => b.End <= b.Start)) return BlockProblem.EndNotAfterStart;

        var sorted = Sorted(blocks);
        for (var i = 1; i < sorted.Count; i++)
            if (sorted[i].Start < sorted[i - 1].End) return BlockProblem.Overlap;

        return BlockProblem.None;
    }

    /// <summary>Los días entre las dos fechas (incluidas) que caen en alguno de esos días de la semana, en orden.</summary>
    public static IReadOnlyList<DateOnly> DatesInRange(DateOnly from, DateOnly to, IReadOnlyCollection<DayOfWeek> weekdays)
    {
        var days = new List<DateOnly>();
        for (var day = from; day <= to; day = day.AddDays(1))
            if (weekdays.Contains(day.DayOfWeek)) days.Add(day);
        return days;
    }

    public static IReadOnlyList<(TimeOnly Start, TimeOnly End)> Sorted(IReadOnlyList<(TimeOnly Start, TimeOnly End)> blocks)
        => blocks.OrderBy(b => b.Start).ThenBy(b => b.End).ToList();
}
