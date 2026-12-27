using Flt.Application.Orders;
using Flt.Domain.Agenda;
using Flt.Domain.Catalog;
using Flt.Domain.Orders;
using Flt.Domain.Pickup;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Orders;

public sealed class OrderStore(FltDbContext db) : IOrderStore
{
    public Task<Customer?> FindCustomerByEmailAsync(string normalizedEmail, CancellationToken cancellationToken)
        => db.Customers.FirstOrDefaultAsync(c => c.NormalizedEmail == normalizedEmail, cancellationToken);

    public Task<Customer?> FindCustomerByPhoneAsync(string normalizedPhone, CancellationToken cancellationToken)
        => db.Customers.Where(c => c.NormalizedPhone == normalizedPhone)
            .OrderBy(c => c.NormalizedEmail != "") // primero los que no tienen correo
            .ThenByDescending(c => db.Orders.Where(o => o.CustomerId == c.Id).Max(o => (DateTime?)o.CreatedAtUtc)) // el más reciente
            .ThenBy(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);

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

    public async Task<IReadOnlyList<OrderListRow>> ListOrdersAsync(OrderStatus? status, IReadOnlyCollection<OrderType> types, CancellationToken cancellationToken)
    {
        var query = db.Orders.AsNoTracking().Where(o => (status == null || o.Status == status) && types.Contains(o.Type));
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

    public void AddLine(OrderLine line) => db.OrderLines.Add(line);

    public async Task<IReadOnlyList<OrderLine>> ListLinesAsync(Guid orderId, CancellationToken cancellationToken)
        => (await db.OrderLines.AsNoTracking().Where(l => l.OrderId == orderId).ToListAsync(cancellationToken)).OrderBy(l => l.ProductName).ThenBy(l => l.Id).ToList();

    public async Task<IReadOnlyList<Product>> ListProductsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        => ids.Count == 0 ? [] : await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(cancellationToken);

    public async Task<Guid?> DeductStockAsync(IReadOnlyList<(Guid ProductId, int Quantity)> lines, CancellationToken cancellationToken)
    {
        // Siempre en el mismo orden: dos órdenes con los mismos productos no se esperan una a la otra en círculo.
        foreach (var (productId, quantity) in lines.OrderBy(l => l.ProductId))
        {
            // Un solo UPDATE condicionado: baja solo si alcanza, sin leer antes, así dos órdenes a la vez nunca pasan de la existencia.
            var rows = await db.Products.Where(p => p.Id == productId && p.Stock >= quantity)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock - quantity), cancellationToken);
            if (rows == 0) return productId;
        }

        return null;
    }

    public async Task<Guid?> SaveDeductingStockAsync(IReadOnlyList<(Guid ProductId, int Quantity)> lines, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await DeductStockAsync(lines, cancellationToken) is { } lacking) return lacking; // al salir sin confirmar, la transacción se deshace
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task SaveRestoringStockAsync(Order order, CancellationToken cancellationToken)
    {
        if (!order.IsEquipment)
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        await SaveCancelledAsync(order, cancellationToken);
    }

    public async Task<bool> SaveCancelledStoreOrderAsync(Order order, CancellationToken cancellationToken)
        => await SaveCancelledAsync(order, cancellationToken);

    private async Task<bool> SaveCancelledAsync(Order order, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var orderId = order.Id;
        // La marca se pone primero y con condición: quien la pone es el único que devuelve la existencia.
        var marked = await db.Orders.Where(o => o.Id == orderId && !o.StockRestored)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.StockRestored, true), cancellationToken);
        if (marked == 1)
        {
            foreach (var line in (await db.OrderLines.AsNoTracking().Where(l => l.OrderId == orderId).ToListAsync(cancellationToken)).OrderBy(l => l.ProductId))
            {
                var productId = line.ProductId;
                var quantity = line.Quantity;
                await db.Products.Where(p => p.Id == productId)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock + quantity), cancellationToken);
            }
        }

        // 025: la hora de recogida vuelve a quedar libre en el mismo momento en que la orden se cancela.
        if (order.IsStore)
        {
            await db.PickupBookings.Where(b => b.OrderId == orderId && b.Status != PickupBookingStatus.Released)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, PickupBookingStatus.Released).SetProperty(b => b.HeldUntilUtc, (DateTime?)null), cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return marked == 1;
    }

    public async Task<bool> SaveDeliveredStoreOrderAsync(Order order, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var orderId = order.Id;
        var closedAt = order.ClosedAtUtc;
        // Quien la cierra primero la entrega; el que llega después no encuentra una orden Pendiente y no guarda su pago.
        var marked = await db.Orders.Where(o => o.Id == orderId && o.Status == OrderStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, OrderStatus.Closed).SetProperty(o => o.ClosedAtUtc, closedAt), cancellationToken);
        if (marked == 0) return false; // al salir sin confirmar, la transacción se deshace
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<Order>> ListPendingStoreOrdersPickedUpBeforeForUpdateAsync(DateTime pickupAtOrBeforeUtc, CancellationToken cancellationToken)
        => await db.Orders.Where(o => o.Type == OrderType.Store && o.Status == OrderStatus.Pending && o.PickupAtUtc != null && o.PickupAtUtc <= pickupAtOrBeforeUtc)
            .ToListAsync(cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
