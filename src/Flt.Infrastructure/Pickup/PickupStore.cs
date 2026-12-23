using Flt.Application.Agenda;
using Flt.Application.Pickup;
using Flt.Domain.Pickup;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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

    public async Task<IReadOnlyList<PickupBooking>> ListOpenBookingsOfOrderAsync(Guid orderId, CancellationToken cancellationToken)
        => await db.PickupBookings.Where(b => b.OrderId == orderId && b.Status != PickupBookingStatus.Released).ToListAsync(cancellationToken);

    public async Task<IExclusiveScope> BeginExclusiveAsync(Guid pointId, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Un candado por punto hasta el final de la transacción: el segundo cliente espera y luego cuenta lo que dejó el primero.
        if (db.Database.IsNpgsql())
        {
            var bytes = pointId.ToByteArray();
            long key = BitConverter.ToInt64(bytes, 0) ^ BitConverter.ToInt64(bytes, 8) ^ 0x464C5450L;
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
        }

        return new Scope(transaction);
    }

    private sealed class Scope(IDbContextTransaction transaction) : IExclusiveScope
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
