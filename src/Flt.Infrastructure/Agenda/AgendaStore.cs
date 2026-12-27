using Flt.Application.Agenda;
using Flt.Application.Settings;
using Flt.Domain;
using Flt.Domain.Agenda;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flt.Infrastructure.Agenda;

public sealed class AgendaStore(FltDbContext db, Flt.Application.Common.IClock clock) : IAgendaStore
{
    public async Task<IExclusiveScope> BeginExclusiveAsync(Area area, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // CIT-05: un candado por área hasta el final de la transacción; el segundo espera y luego ve lo que dejó el primero.
        if (db.Database.IsNpgsql())
        {
            long key = 0x464C5400L + (int)area;
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
        }

        return new Scope(transaction);
    }

    public async Task<IReadOnlyList<Appointment>> ListActiveAppointmentsAsync(Area area, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
    {
        // Una hora propuesta solo se aparta hasta que vence (CIT-08).
        var now = clock.UtcNow.UtcDateTime;
        return await db.Appointments
            .Where(a => a.Area == area && a.StartUtc >= fromUtc && a.StartUtc < toUtc
                        && (a.Status == AppointmentStatus.Pending || a.Status == AppointmentStatus.Approved
                            || (a.Status == AppointmentStatus.Proposed && a.ProposalExpiresAtUtc > now)))
            .OrderBy(a => a.StartUtc).ToListAsync(cancellationToken);
    }

    public Task<Appointment?> FindAppointmentByOrderAsync(Guid orderId, CancellationToken cancellationToken)
        => db.Appointments.FirstOrDefaultAsync(a => a.OrderId == orderId, cancellationToken);

    public async Task<IReadOnlyList<SlotHold>> ListActiveHoldsAsync(Area area, DateTime fromUtc, DateTime toUtc, DateTime nowUtc, CancellationToken cancellationToken)
        => await db.SlotHolds
            .Where(h => h.Area == area && h.StartUtc >= fromUtc && h.StartUtc < toUtc && h.ExpiresAtUtc > nowUtc)
            .OrderBy(h => h.StartUtc).ToListAsync(cancellationToken);

    public Task<SlotHold?> FindHoldAsync(Guid id, CancellationToken cancellationToken)
        => db.SlotHolds.FirstOrDefaultAsync(h => h.Id == id, cancellationToken);

    public Task<int> CountActiveHoldsAsync(Area area, string visitorId, DateTime nowUtc, Guid? exceptHoldId, CancellationToken cancellationToken)
        => db.SlotHolds.CountAsync(h => h.Area == area && h.VisitorId == visitorId && h.ExpiresAtUtc > nowUtc && h.Id != exceptHoldId, cancellationToken);

    public Task<int> CountActiveHoldsByAddressAsync(Area area, string addressHash, DateTime nowUtc, Guid? exceptHoldId, CancellationToken cancellationToken)
        => db.SlotHolds.CountAsync(h => h.Area == area && h.AddressHash == addressHash && h.ExpiresAtUtc > nowUtc && h.Id != exceptHoldId, cancellationToken);

    public async Task DeleteExpiredHoldsAsync(Area area, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var cutoff = nowUtc.AddHours(-1); // un apartado vencido sigue una hora más: ver BOT-07
        var expired = await db.SlotHolds.Where(h => h.Area == area && h.ExpiresAtUtc <= cutoff).ToListAsync(cancellationToken);
        db.SlotHolds.RemoveRange(expired);
        if (expired.Count > 0) await db.SaveChangesAsync(cancellationToken);
    }

    public void AddHold(SlotHold hold) => db.SlotHolds.Add(hold);

    public void RemoveHold(SlotHold hold) => db.SlotHolds.Remove(hold);

    public void AddAppointment(Appointment appointment) => db.Appointments.Add(appointment);

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e)
        {
            throw new DuplicateRecordException(e);
        }
    }

    private sealed class Scope(IDbContextTransaction transaction) : IExclusiveScope
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
