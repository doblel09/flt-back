namespace Flt.Domain.Availability;

/// <summary>
/// Un bloque de horas en que un área recibe clientes un día (DIS-01). Un día sin bloques está cerrado.
/// En electrónicos cada bloque es de un punto de recogida (DIS-03); en intercomunicación nunca lo tiene.
/// </summary>
public sealed class AvailabilityBlock
{
    // Para EF Core.
    private AvailabilityBlock() { }

    public Guid Id { get; private set; }
    public Area Area { get; private set; }
    public DateOnly Date { get; private set; }
    public TimeOnly Start { get; private set; }
    public TimeOnly End { get; private set; }

    /// <summary>El punto de recogida. Obligatorio en electrónicos, vacío en intercomunicación.</summary>
    public Guid? PickupPointId { get; private set; }

    public static AvailabilityBlock Create(Area area, DateOnly date, TimeOnly start, TimeOnly end, Guid? pickupPointId = null)
    {
        if (end <= start) throw new ArgumentException("La hora final debe ser mayor que la inicial.", nameof(end));
        if (!IsValidScope(area, pickupPointId))
            throw new ArgumentException("Un bloque de electrónicos lleva un punto de recogida y uno de intercomunicación no.", nameof(pickupPointId));
        return new AvailabilityBlock { Id = Guid.NewGuid(), Area = area, Date = date, Start = start, End = end, PickupPointId = pickupPointId };
    }

    /// <summary>Electrónicos pide un punto; intercomunicación no admite ninguno.</summary>
    public static bool IsValidScope(Area area, Guid? pickupPointId) => area == Area.Electronics ? pickupPointId is not null : pickupPointId is null;
}
