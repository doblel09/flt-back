using Flt.Domain;
using Flt.Domain.Agenda;

namespace Flt.Application.Agenda;

/// <summary>Un turno exclusivo sobre un área: nadie más aparta ni confirma horas de esa área hasta que termine.</summary>
public interface IExclusiveScope : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

public interface IAgendaStore
{
    /// <summary>En PostgreSQL toma un candado por área (CIT-05); en las pruebas con SQLite solo abre la transacción.</summary>
    Task<IExclusiveScope> BeginExclusiveAsync(Area area, CancellationToken cancellationToken);

    Task<IReadOnlyList<Appointment>> ListActiveAppointmentsAsync(Area area, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken);

    Task<IReadOnlyList<SlotHold>> ListActiveHoldsAsync(Area area, DateTime fromUtc, DateTime toUtc, DateTime nowUtc, CancellationToken cancellationToken);

    Task<SlotHold?> FindHoldAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>028.9: los apartados vigentes de ese visitante en el área, sin contar el que va a reemplazar.</summary>
    Task<int> CountActiveHoldsAsync(Area area, string visitorId, DateTime nowUtc, Guid? exceptHoldId, CancellationToken cancellationToken);

    /// <summary>028.95: los apartados vigentes de esa dirección (su hash con clave) en el área, sin contar el que va a reemplazar.</summary>
    Task<int> CountActiveHoldsByAddressAsync(Area area, string addressHash, DateTime nowUtc, Guid? exceptHoldId, CancellationToken cancellationToken);

    /// <summary>Borra los apartados vencidos hace más de una hora. Los vencidos recientes se conservan: confirmarlos dice que la hora se ocupó (BOT-07). Un vencido ya no ocupa la hora.</summary>
    Task DeleteExpiredHoldsAsync(Area area, DateTime nowUtc, CancellationToken cancellationToken);

    void AddHold(SlotHold hold);

    void RemoveHold(SlotHold hold);

    void AddAppointment(Appointment appointment);

    /// <summary>La cita de la orden, para cambiarla.</summary>
    Task<Appointment?> FindAppointmentByOrderAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Los cambios de la cita y del apartado se guardan juntos.</summary>
    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IAgendaService
{
    Task<SlotsDto> FindSlotsAsync(Area area, FindSlotsRequest request, CancellationToken cancellationToken);

    Task<HoldDto> HoldAsync(Area area, HoldSlotRequest request, CancellationToken cancellationToken);

    Task ReleaseHoldAsync(Guid holdId, CancellationToken cancellationToken);

    /// <summary>
    /// Convierte el apartado en una cita Pendiente (CIT-06). Si el apartado venció y la hora ya se ocupó, falla con
    /// HORA_NO_DISPONIBLE y otras horas (BOT-07). Lo usa la solicitud de reparación (012).
    /// </summary>
    /// <remarks>
    /// <paramref name="requiredMinutes"/> (021): la duración que necesita la orden; un apartado más corto falla con HORA_NO_DISPONIBLE.
    /// <paramref name="beforeSave"/> corre dentro de la transacción de la hora, justo antes de guardar: si lanza, no se guarda nada (todo o nada).
    /// </remarks>
    Task<AppointmentDto> ConfirmHoldAsync(Guid holdId, Guid? orderId, CancellationToken cancellationToken, int? requiredMinutes = null, Func<CancellationToken, Task>? beforeSave = null);

    /// <summary>CIT-08: mueve la cita pendiente a otra hora de las ofrecidas y la aparta 24 horas para el cliente.</summary>
    Task<AppointmentDto> ProposeAsync(Guid orderId, string? date, string? start, CancellationToken cancellationToken);

    Task<AgendaDto> GetAgendaAsync(Area area, string? from, CancellationToken cancellationToken);
}
