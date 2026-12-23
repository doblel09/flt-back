namespace Flt.Domain.Agenda;

public enum AppointmentStatus { Pending, Approved, Rejected, Cancelled }

/// <summary>
/// Una cita de visita. Nace Pendiente y ocupa su hora desde que se crea (CIT-06); rechazada o cancelada la libera.
/// Las horas van en UTC; la agenda las muestra en la de Santo Domingo.
/// </summary>
public sealed class Appointment
{
    // Para EF Core.
    private Appointment() { }

    public Guid Id { get; private set; }
    public Area Area { get; private set; }
    public DateTime StartUtc { get; private set; }
    public DateTime EndUtc { get; private set; }

    /// <summary>El punto de la visita: de ahí se mide el viaje entre visitas.</summary>
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }

    /// <summary>El viaje estimado desde la visita anterior del mismo día; vacío si fue la primera.</summary>
    public int? TravelMinutesBefore { get; private set; }

    public AppointmentStatus Status { get; private set; }

    /// <summary>La hora que propone el negocio en lugar de la pedida (014).</summary>
    public DateTime? ProposedStartUtc { get; private set; }

    /// <summary>La orden a la que pertenece; vacía hasta que 012 la cree.</summary>
    public Guid? OrderId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public bool OccupiesSlot => Status is AppointmentStatus.Pending or AppointmentStatus.Approved;

    public static Appointment Create(Area area, DateTime startUtc, DateTime endUtc, double latitude, double longitude, int? travelMinutesBefore, DateTime nowUtc, Guid? orderId = null)
    {
        if (endUtc <= startUtc) throw new ArgumentException("La cita debe terminar después de empezar.");
        return new Appointment
        {
            Id = Guid.NewGuid(), Area = area, StartUtc = startUtc, EndUtc = endUtc, Latitude = latitude, Longitude = longitude,
            TravelMinutesBefore = travelMinutesBefore, Status = AppointmentStatus.Pending, CreatedAtUtc = nowUtc, OrderId = orderId,
        };
    }

    public void Approve() => Status = Status == AppointmentStatus.Pending ? AppointmentStatus.Approved : throw new InvalidOperationException("Solo se aprueba una cita pendiente.");

    public void Reject() => Status = Status == AppointmentStatus.Pending ? AppointmentStatus.Rejected : throw new InvalidOperationException("Solo se rechaza una cita pendiente.");

    public void Cancel() => Status = OccupiesSlot ? AppointmentStatus.Cancelled : throw new InvalidOperationException("La cita ya no está activa.");
}

/// <summary>Una hora apartada por 10 minutos mientras el cliente completa la orden (CIT-04).</summary>
public sealed class SlotHold
{
    private SlotHold() { }

    public Guid Id { get; private set; }
    public Area Area { get; private set; }
    public DateTime StartUtc { get; private set; }
    public DateTime EndUtc { get; private set; }
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public int? TravelMinutesBefore { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }

    public bool IsActive(DateTime nowUtc) => ExpiresAtUtc > nowUtc;

    public static SlotHold Create(Area area, DateTime startUtc, DateTime endUtc, double latitude, double longitude, int? travelMinutesBefore, DateTime nowUtc)
        => new()
        {
            Id = Guid.NewGuid(), Area = area, StartUtc = startUtc, EndUtc = endUtc, Latitude = latitude, Longitude = longitude,
            TravelMinutesBefore = travelMinutesBefore, ExpiresAtUtc = nowUtc.AddMinutes(SlotPlanner.HoldMinutes),
        };
}
