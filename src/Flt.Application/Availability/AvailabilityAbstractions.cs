using Flt.Domain;
using Flt.Domain.Availability;

namespace Flt.Application.Availability;

public interface IAvailabilityStore
{
    /// <summary>
    /// Los bloques de un área entre dos fechas, ambas incluidas. <paramref name="pickupPointId"/> vacío trae los de intercomunicación
    /// (los que no tienen punto); con un punto, solo los de ese punto (DIS-03).
    /// </summary>
    Task<IReadOnlyList<AvailabilityBlock>> ListAsync(Area area, DateOnly from, DateOnly to, CancellationToken cancellationToken, Guid? pickupPointId = null);

    /// <summary>Los bloques de electrónicos de todos los puntos entre dos fechas, ambas incluidas.</summary>
    Task<IReadOnlyList<AvailabilityBlock>> ListPickupBlocksAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    void Add(AvailabilityBlock block);

    void Remove(IEnumerable<AvailabilityBlock> blocks);

    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IAvailabilityService
{
    /// <summary>Intercomunicación no lleva punto; electrónicos siempre lo lleva (DIS-03): lo contrario es 400 PUNTO_INVALIDO.</summary>
    Task<AvailabilityDto> GetAsync(Area area, CancellationToken cancellationToken, Guid? pickupPointId = null);

    Task<AvailabilityDto> SetDayAsync(Area area, SetDayRequest request, CancellationToken cancellationToken, Guid? pickupPointId = null);

    Task<RangeResultDto> ApplyRangeAsync(Area area, ApplyRangeRequest request, CancellationToken cancellationToken, Guid? pickupPointId = null);
}
