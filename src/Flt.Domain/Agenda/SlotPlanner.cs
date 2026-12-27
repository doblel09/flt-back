namespace Flt.Domain.Agenda;

/// <summary>
/// Una visita (o un apartado) del mismo día. Los minutos van desde la medianoche, en hora de Santo Domingo.
/// <paramref name="TravelMinutes"/> es el viaje entre esa visita y la que se quiere agendar (el mismo en los dos sentidos).
/// </summary>
public sealed record BusyVisit(int StartMinute, int EndMinute, int TravelMinutes);

/// <summary>Las reglas de las horas ofrecidas (CIT-01, CIT-02, CIT-03), sin base de datos, reloj ni servicio de rutas.</summary>
public static class SlotPlanner
{
    public const int VisitDurationMinutes = 60;
    public const int StepMinutes = 30;
    public const int HoldMinutes = 10;

    /// <summary>028.9 (END-07): los apartados vigentes que un mismo visitante puede tener en un área. Cambiar de hora reemplaza el apartado y no suma.</summary>
    public const int MaxHoldsPerVisitor = 2;

    /// <summary>
    /// Las horas de inicio posibles de un día, en minutos desde la medianoche.
    /// Cada hora cabe en un bloque publicado, cae en :00 o :30, no está antes de <paramref name="earliestMinute"/> y deja el viaje
    /// y el margen hacia la visita anterior y hacia la siguiente. La primera visita del día no cuenta el viaje desde el punto de partida.
    /// </summary>
    public static IReadOnlyList<int> Plan(
        IReadOnlyList<(int Start, int End)> blocks, IReadOnlyList<BusyVisit> busy, int bufferMinutes, int? earliestMinute = null,
        int durationMinutes = VisitDurationMinutes)
    {
        var slots = new SortedSet<int>();
        foreach (var (blockStart, blockEnd) in blocks)
        {
            var first = (blockStart + StepMinutes - 1) / StepMinutes * StepMinutes;
            for (var start = first; start + durationMinutes <= blockEnd; start += StepMinutes)
            {
                if (earliestMinute is { } earliest && start < earliest) continue;
                if (Fits(start, start + durationMinutes, busy, bufferMinutes)) slots.Add(start);
            }
        }

        return slots.ToList();
    }

    private static bool Fits(int start, int end, IReadOnlyList<BusyVisit> busy, int bufferMinutes)
    {
        foreach (var other in busy)
        {
            var gap = other.TravelMinutes + bufferMinutes;
            // Si la otra empieza antes que esta, esta es la siguiente: hay que dejar el viaje desde donde terminó.
            // Si empieza después (o a la vez), esta es la anterior: hay que dejar el viaje hasta donde empieza.
            if (other.StartMinute < start ? other.EndMinute + gap > start : end + gap > other.StartMinute) return false;
        }

        return true;
    }
}
