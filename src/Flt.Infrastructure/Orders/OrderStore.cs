using Flt.Application.Orders;
using Flt.Domain.Agenda;
using Flt.Domain.Orders;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Orders;

public sealed class OrderStore(FltDbContext db) : IOrderStore
{
    public Task<Customer?> FindCustomerByEmailAsync(string normalizedEmail, CancellationToken cancellationToken)
        => db.Customers.FirstOrDefaultAsync(c => c.NormalizedEmail == normalizedEmail, cancellationToken);

    public void AddCustomer(Customer customer) => db.Customers.Add(customer);

    public void AddOrder(Order order) => db.Orders.Add(order);

    public void AddRepairRequest(RepairRequest repair) => db.RepairRequests.Add(repair);

    public async Task<int> NextNumberAsync(CancellationToken cancellationToken)
    {
        // PostgreSQL: una secuencia, que nunca entrega dos veces el mismo número aunque dos clientes manden a la vez.
        if (db.Database.IsNpgsql())
            return await db.Database.SqlQuery<int>($"""SELECT nextval('"OrderNumberSeq"')::int AS "Value" """).SingleAsync(cancellationToken);
        // SQLite (pruebas): una sola conexión a la vez; el índice único cuida el resto.
        return (await db.Orders.MaxAsync(o => (int?)o.Number, cancellationToken) ?? 0) + 1;
    }

    public Task<Order?> FindOrderByTrackingCodeAsync(string trackingCode, CancellationToken cancellationToken)
        => db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.TrackingCode == trackingCode, cancellationToken);

    public Task<Order?> FindOrderAsync(Guid id, CancellationToken cancellationToken) => db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public Task<Customer?> FindCustomerAsync(Guid id, CancellationToken cancellationToken) => db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<RepairRequest?> FindRepairRequestAsync(Guid orderId, CancellationToken cancellationToken)
        => db.RepairRequests.AsNoTracking().FirstOrDefaultAsync(r => r.OrderId == orderId, cancellationToken);

    public Task<Appointment?> FindAppointmentAsync(Guid orderId, CancellationToken cancellationToken)
        => db.Appointments.AsNoTracking().FirstOrDefaultAsync(a => a.OrderId == orderId, cancellationToken);

    public Task<Order?> FindOrderForUpdateAsync(Guid id, CancellationToken cancellationToken) => db.Orders.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public Task<Order?> FindOrderByTrackingCodeForUpdateAsync(string trackingCode, CancellationToken cancellationToken)
        => db.Orders.FirstOrDefaultAsync(o => o.TrackingCode == trackingCode, cancellationToken);

    public Task<Appointment?> FindAppointmentForUpdateAsync(Guid orderId, CancellationToken cancellationToken)
        => db.Appointments.FirstOrDefaultAsync(a => a.OrderId == orderId, cancellationToken);

    public async Task<IReadOnlyList<OrderListRow>> ListOrdersAsync(OrderStatus? status, CancellationToken cancellationToken)
    {
        var query = db.Orders.AsNoTracking().Where(o => status == null || o.Status == status);
        var rows = await (from o in query
                          join c in db.Customers.AsNoTracking() on o.CustomerId equals c.Id
                          join a in db.Appointments.AsNoTracking() on o.Id equals a.OrderId into appointments
                          from a in appointments.DefaultIfEmpty()
                          select new { Order = o, Customer = c, Appointment = a }).ToListAsync(cancellationToken);
        return rows.OrderByDescending(r => r.Order.Number).Select(r => new OrderListRow(r.Order, r.Customer, r.Appointment)).ToList();
    }

    public void AddNote(OrderNote note) => db.OrderNotes.Add(note);

    public async Task<IReadOnlyList<OrderNote>> ListNotesAsync(Guid orderId, CancellationToken cancellationToken)
        => (await db.OrderNotes.AsNoTracking().Where(n => n.OrderId == orderId).ToListAsync(cancellationToken)).OrderByDescending(n => n.CreatedAtUtc).ToList();

    public void AddPayment(Payment payment) => db.Payments.Add(payment);

    public async Task<IReadOnlyList<Payment>> ListPaymentsAsync(Guid orderId, CancellationToken cancellationToken)
        => (await db.Payments.AsNoTracking().Where(p => p.OrderId == orderId).ToListAsync(cancellationToken)).OrderBy(p => p.CreatedAtUtc).ToList();

    public async Task<IReadOnlyList<Order>> ListOrdersByCustomerForUpdateAsync(Guid customerId, CancellationToken cancellationToken)
        => await db.Orders.Where(o => o.CustomerId == customerId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Order>> ListClosedBeforeForUpdateAsync(DateTime closedBeforeUtc, CancellationToken cancellationToken)
        => await db.Orders.Where(o => o.DataErasedAtUtc == null && o.ClosedAtUtc != null && o.ClosedAtUtc <= closedBeforeUtc
                                       && (o.Status == OrderStatus.Closed || o.Status == OrderStatus.Cancelled)).ToListAsync(cancellationToken);

    public Task<Customer?> FindCustomerForUpdateAsync(Guid id, CancellationToken cancellationToken) => db.Customers.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<RepairRequest?> FindRepairRequestForUpdateAsync(Guid orderId, CancellationToken cancellationToken)
        => db.RepairRequests.FirstOrDefaultAsync(r => r.OrderId == orderId, cancellationToken);

    public async Task RemoveNotesAsync(Guid orderId, CancellationToken cancellationToken)
        => db.OrderNotes.RemoveRange(await db.OrderNotes.Where(n => n.OrderId == orderId).ToListAsync(cancellationToken));

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
