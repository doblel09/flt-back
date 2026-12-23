namespace Flt.Domain.Availability;

/// <summary>Un bloque de horas en que un área recibe clientes un día (DIS-01). Un día sin bloques está cerrado.</summary>
public sealed class AvailabilityBlock
{
    // Para EF Core.
    private AvailabilityBlock() { }

    public Guid Id { get; private set; }
    public Area Area { get; private set; }
    public DateOnly Date { get; private set; }
    public TimeOnly Start { get; private set; }
    public TimeOnly End { get; private set; }

    public static AvailabilityBlock Create(Area area, DateOnly date, TimeOnly start, TimeOnly end)
    {
        if (end <= start) throw new ArgumentException("La hora final debe ser mayor que la inicial.", nameof(end));
        return new AvailabilityBlock { Id = Guid.NewGuid(), Area = area, Date = date, Start = start, End = end };
    }
}
