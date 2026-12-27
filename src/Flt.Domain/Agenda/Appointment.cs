namespace Flt.Domain.Agenda;

public enum AppointmentStatus { Pending, Approved, Rejected, Cancelled, Proposed }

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

    /// <summary>La hora que pidió el cliente, mientras el negocio le propone otra (CIT-08).</summary>
    public DateTime? RequestedStartUtc { get; private set; }

    /// <summary>Hasta cuándo se aparta la hora propuesta; pasada, se libera (CIT-08).</summary>
    public DateTime? ProposalExpiresAtUtc { get; private set; }

    /// <summary>Por qué el negocio rechazó la cita (CIT-07).</summary>
    public string? RejectionReason { get; private set; }

    public const int MaxReasonLength = 300;

    /// <summary>Horas que el negocio aparta una hora propuesta.</summary>
    public const int ProposalHours = 24;

    /// <summary>El cliente cancela hasta estas horas antes de la cita (CIT-09).</summary>
    public const int CancellationHours = 6;

    /// <summary>La orden a la que pertenece; vacía hasta que 012 la cree.</summary>
    public Guid? OrderId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public bool OccupiesSlot => Status is AppointmentStatus.Pending or AppointmentStatus.Approved or AppointmentStatus.Proposed;

    /// <summary>Ocupa su hora ahora: una propuesta vencida ya no la aparta.</summary>
    public bool OccupiesSlotAt(DateTime nowUtc) => Status switch
    {
        AppointmentStatus.Pending or AppointmentStatus.Approved => true,
        AppointmentStatus.Proposed => ProposalExpiresAtUtc > nowUtc,
        _ => false,
    };

    public bool IsProposalExpired(DateTime nowUtc) => Status == AppointmentStatus.Proposed && ProposalExpiresAtUtc <= nowUtc;

    /// <summary>CIT-09: el cliente cancela si faltan al menos 6 horas; con 5 h 59 min ya no.</summary>
    public bool CanBeCancelledByCustomer(DateTime nowUtc) => Status is AppointmentStatus.Pending or AppointmentStatus.Approved && StartUtc - nowUtc >= TimeSpan.FromHours(CancellationHours);

    public static Appointment Create(Area area, DateTime startUtc, DateTime endUtc, double latitude, double longitude, int? travelMinutesBefore, DateTime nowUtc, Guid? orderId = null)
    {
        if (endUtc <= startUtc) throw new ArgumentException("La cita debe terminar después de empezar.");
        return new Appointment
        {
            Id = Guid.NewGuid(), Area = area, StartUtc = startUtc, EndUtc = endUtc, Latitude = latitude, Longitude = longitude,
            TravelMinutesBefore = travelMinutesBefore, Status = AppointmentStatus.Pending, CreatedAtUtc = nowUtc, OrderId = orderId,
        };
    }

    /// <summary>SEG-07: el punto de la visita se borra; la hora y el estado se conservan.</summary>
    public void EraseLocation()
    {
        Latitude = 0;
        Longitude = 0;
        RejectionReason = null; // texto libre escrito por el negocio sobre el cliente
    }

    public void Approve() => Status = Status == AppointmentStatus.Pending ? AppointmentStatus.Approved : throw new InvalidOperationException("Solo se aprueba una cita pendiente.");

    public void Reject() => Reject(null);

    public void Reject(string? reason)
    {
        if (Status != AppointmentStatus.Pending) throw new InvalidOperationException("Solo se rechaza una cita pendiente.");
        Status = AppointmentStatus.Rejected;
        RejectionReason = reason;
    }

    /// <summary>CIT-08: el negocio propone otra hora; esa hora queda apartada 24 horas para el cliente.</summary>
    public void Propose(DateTime startUtc, DateTime endUtc, int? travelMinutesBefore, DateTime nowUtc)
    {
        if (Status != AppointmentStatus.Pending) throw new InvalidOperationException("Solo se propone otra hora en una cita pendiente.");
        if (endUtc <= startUtc) throw new ArgumentException("La cita debe terminar después de empezar.");
        RequestedStartUtc = StartUtc;
        StartUtc = startUtc;
        EndUtc = endUtc;
        TravelMinutesBefore = travelMinutesBefore;
        ProposalExpiresAtUtc = nowUtc.AddHours(ProposalHours);
        Status = AppointmentStatus.Proposed;
    }

    /// <summary>El cliente acepta la hora propuesta: la cita queda aprobada.</summary>
    public void AcceptProposal(DateTime nowUtc)
    {
        if (Status != AppointmentStatus.Proposed || IsProposalExpired(nowUtc)) throw new InvalidOperationException("La hora propuesta ya no está disponible.");
        Status = AppointmentStatus.Approved;
        ProposalExpiresAtUtc = null;
    }

    /// <summary>El cliente rechaza la hora propuesta: se libera.</summary>
    public void DeclineProposal()
    {
        if (Status != AppointmentStatus.Proposed) throw new InvalidOperationException("No hay una hora propuesta.");
        Status = AppointmentStatus.Cancelled;
    }

    public void Cancel() => Status = OccupiesSlot ? AppointmentStatus.Cancelled : throw new InvalidOperationException("La cita ya no está activa.");

    public static string? CleanReason(string? reason)
    {
        var text = reason?.Trim();
        return string.IsNullOrEmpty(text) || text.Length > MaxReasonLength ? null : text;
    }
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

    /// <summary>028.9: la sesión del visitante que apartó la hora (un identificador al azar, no un dato personal). Vacío en lo anterior.</summary>
    public string? VisitorId { get; private set; }

    /// <summary>028.95: hash con clave de la dirección real de quien apartó (nunca la dirección). Se borra con el apartado.</summary>
    public string? AddressHash { get; private set; }

    public bool IsActive(DateTime nowUtc) => ExpiresAtUtc > nowUtc;

    public static SlotHold Create(Area area, DateTime startUtc, DateTime endUtc, double latitude, double longitude, int? travelMinutesBefore, DateTime nowUtc, string? visitorId = null, string? addressHash = null)
        => new()
        {
            Id = Guid.NewGuid(), Area = area, StartUtc = startUtc, EndUtc = endUtc, Latitude = latitude, Longitude = longitude,
            TravelMinutesBefore = travelMinutesBefore, ExpiresAtUtc = nowUtc.AddMinutes(SlotPlanner.HoldMinutes), VisitorId = visitorId, AddressHash = addressHash,
        };
}
