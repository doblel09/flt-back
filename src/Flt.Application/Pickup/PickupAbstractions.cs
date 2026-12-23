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
}
