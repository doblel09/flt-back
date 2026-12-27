using Flt.Application.Availability;
using Flt.Domain;
using Flt.Domain.Availability;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Availability;

public sealed class AvailabilityStore(FltDbContext db) : IAvailabilityStore
{
    public async Task<IReadOnlyList<AvailabilityBlock>> ListAsync(Area area, DateOnly from, DateOnly to, CancellationToken cancellationToken, Guid? pickupPointId = null)
    {
        var blocks = await db.AvailabilityBlocks
            .Where(b => b.Area == area && b.PickupPointId == pickupPointId && b.Date >= from && b.Date <= to).ToListAsync(cancellationToken);
        return blocks.OrderBy(b => b.Date).ThenBy(b => b.Start).ToList();
    }

    public async Task<IReadOnlyList<AvailabilityBlock>> ListPickupBlocksAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var blocks = await db.AvailabilityBlocks
            .Where(b => b.Area == Area.Electronics && b.PickupPointId != null && b.Date >= from && b.Date <= to).ToListAsync(cancellationToken);
        return blocks.OrderBy(b => b.Date).ThenBy(b => b.Start).ToList();
    }

    public void Add(AvailabilityBlock block) => db.AvailabilityBlocks.Add(block);

    public void Remove(IEnumerable<AvailabilityBlock> blocks) => db.AvailabilityBlocks.RemoveRange(blocks);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
