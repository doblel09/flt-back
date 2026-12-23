using Flt.Domain;
using Flt.Domain.Availability;

namespace Flt.Application.Availability;

public interface IAvailabilityStore
{
    /// <summary>Los bloques de un área entre dos fechas, ambas incluidas.</summary>
    Task<IReadOnlyList<AvailabilityBlock>> ListAsync(Area area, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    void Add(AvailabilityBlock block);

    void Remove(IEnumerable<AvailabilityBlock> blocks);

    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IAvailabilityService
{
    Task<AvailabilityDto> GetAsync(Area area, CancellationToken cancellationToken);

    Task<AvailabilityDto> SetDayAsync(Area area, SetDayRequest request, CancellationToken cancellationToken);

    Task<RangeResultDto> ApplyRangeAsync(Area area, ApplyRangeRequest request, CancellationToken cancellationToken);
}
