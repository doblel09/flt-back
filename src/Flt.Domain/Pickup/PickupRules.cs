namespace Flt.Domain.Pickup;

/// <summary>Las horas de recogida de un punto y su cupo (TIE-01), sin base de datos ni reloj.</summary>
public static class PickupRules
{
    /// <summary>Cada hora entera (en punto) que cabe dentro de los bloques, en minutos desde la medianoche: de 08:00 a 11:30 salen 08:00, 09:00 y 10:00.</summary>
    public static IReadOnlyList<int> HourStarts(IEnumerable<(TimeOnly Start, TimeOnly End)> blocks)
    {
        var starts = new SortedSet<int>();
        foreach (var (start, end) in blocks)
        {
            var startMinute = start.Hour * 60 + start.Minute;
            var endMinute = end.Hour * 60 + end.Minute;
            for (var minute = (startMinute + 59) / 60 * 60; minute + 60 <= endMinute; minute += 60)
                starts.Add(minute);
        }

        return starts.ToList();
    }

    /// <summary>Queda cupo si lo ocupado no llega al cupo del punto.</summary>
    public static bool HasRoom(int capacity, int occupied) => occupied < capacity;
}
