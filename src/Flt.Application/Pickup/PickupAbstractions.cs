using Flt.Application.Agenda;
using Flt.Application.Availability;
using Flt.Domain.Pickup;

namespace Flt.Application.Pickup;

public interface IPickupStore
{
    Task<IReadOnlyList<PickupPoint>> ListPointsAsync(bool activeOnly, CancellationToken cancellationToken);

    Task<PickupPoint?> FindPointAsync(Guid id, CancellationToken cancellationToken);

    void AddPoint(PickupPoint point);

    /// <summary>Las recogidas de los puntos que empiezan entre dos momentos UTC (de <paramref name="fromUtc"/> incluido a <paramref name="toUtc"/> excluido). Sin filtrar por estado: la regla de Domain decide cuáles ocupan.</summary>
    Task<IReadOnlyList<PickupBooking>> ListBookingsAsync(IReadOnlyCollection<Guid> pointIds, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken);

    void AddBooking(PickupBooking booking);

    /// <summary>Las recogidas de esa orden que todavía ocupan o apartan un lugar (sin las liberadas), con seguimiento de cambios.</summary>
    Task<IReadOnlyList<PickupBooking>> ListOpenBookingsOfOrderAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>
    /// TIE-05 (cupo): abre la transacción y, en PostgreSQL, toma un candado por punto hasta que termine: dos clientes que piden el último
    /// cupo de una hora se turnan y el segundo ve lo que dejó el primero. En las pruebas con SQLite solo abre la transacción.
    /// </summary>
    Task<IExclusiveScope> BeginExclusiveAsync(Guid pointId, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IPickupService
{
    /// <summary>Los puntos activos con al menos una hora publicada y con cupo libre (TIE-01).</summary>
    Task<IReadOnlyList<PublicPickupPointDto>> ListAvailableAsync(CancellationToken cancellationToken);

    /// <summary>Las horas con cupo de un punto activo. Inactivo o inexistente: 404.</summary>
    Task<PickupHoursDto> GetHoursAsync(Guid pointId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PickupPointDto>> ListAsync(CancellationToken cancellationToken);

    Task<PickupPointDto> CreateAsync(SavePickupPointRequest request, CancellationToken cancellationToken);

    Task<PickupPointDto> UpdateAsync(Guid id, SavePickupPointRequest request, CancellationToken cancellationToken);

    /// <summary>La disponibilidad de un punto (DIS-03): el mismo contrato que la de 008, pero con sus propias horas. Existe aunque el punto esté inactivo.</summary>
    Task<AvailabilityDto> GetAvailabilityAsync(Guid pointId, CancellationToken cancellationToken);

    Task<AvailabilityDto> SetDayAsync(Guid pointId, SetDayRequest request, CancellationToken cancellationToken);

    Task<RangeResultDto> ApplyRangeAsync(Guid pointId, ApplyRangeRequest request, CancellationToken cancellationToken);

    // --- la recogida de una orden de tienda (025) ---

    /// <summary>Abre el turno exclusivo del punto (ver <see cref="IPickupStore.BeginExclusiveAsync"/>). Quien lo abre debe confirmarlo después de reservar y guardar la orden.</summary>
    Task<IExclusiveScope> BeginReservationAsync(Guid pointId, CancellationToken cancellationToken);

    /// <summary>
    /// Dentro del turno del punto: revisa que la hora se ofrezca (día dentro de los próximos 14, hora en punto publicada y todavía por venir)
    /// y que quede cupo, y agrega la recogida Confirmed de la orden (sin guardar). Las recogidas de la misma orden no cuentan: sirve para cambiarla.
    /// Punto inactivo o inexistente: 404 <c>PUNTO_NO_ENCONTRADO</c>. Sin hora ofrecida o sin cupo: 409 <c>HORA_NO_DISPONIBLE</c>.
    /// </summary>
    Task<PickupReservation> ReserveAsync(Guid pointId, string? date, string? start, Guid orderId, CancellationToken cancellationToken);

    /// <summary>Libera, sin guardar, las recogidas abiertas de la orden (para moverla a otra hora).</summary>
    Task ReleaseOrderBookingsAsync(Guid orderId, CancellationToken cancellationToken);
}

/// <summary>La recogida reservada: el punto y la hora (UTC) tomada.</summary>
public sealed record PickupReservation(Flt.Domain.Pickup.PickupPoint Point, DateTime StartUtc);
