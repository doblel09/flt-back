using Flt.Application.Pickup;
using Flt.Domain.Pickup;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Pickup;

public sealed class PickupStore(FltDbContext db) : IPickupStore
{
    public async Task<IReadOnlyList<PickupPoint>> ListPointsAsync(bool activeOnly, CancellationToken cancellationToken)
    {
        var points = await db.PickupPoints.Where(p => !activeOnly || p.IsActive).ToListAsync(cancellationToken);
        return points.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Task<PickupPoint?> FindPointAsync(Guid id, CancellationToken cancellationToken)
        => db.PickupPoints.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public void AddPoint(PickupPoint point) => db.PickupPoints.Add(point);

    public async Task<IReadOnlyList<PickupBooking>> ListBookingsAsync(IReadOnlyCollection<Guid> pointIds, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
        => await db.PickupBookings.Where(b => pointIds.Contains(b.PickupPointId) && b.StartUtc >= fromUtc && b.StartUtc < toUtc).ToListAsync(cancellationToken);

    public void AddBooking(PickupBooking booking) => db.PickupBookings.Add(booking);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
