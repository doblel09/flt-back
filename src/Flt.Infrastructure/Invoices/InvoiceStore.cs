using Flt.Application.Invoices;
using Flt.Domain.Catalog;
using Flt.Domain.Invoices;
using Flt.Domain.Orders;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Invoices;

public sealed class InvoiceStore(FltDbContext db) : IInvoiceStore
{
    public void AddInvoice(Invoice invoice) => db.Invoices.Add(invoice);

    public void AddLines(IEnumerable<InvoiceLine> lines) => db.InvoiceLines.AddRange(lines);

    public void RemoveLines(IEnumerable<InvoiceLine> lines) => db.InvoiceLines.RemoveRange(lines);

    public void AddPayment(Payment payment) => db.Payments.Add(payment);

    public Task<Invoice?> FindAsync(Guid id, CancellationToken cancellationToken)
        => db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    public Task<Invoice?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken)
        => db.Invoices.FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    public async Task<IReadOnlyList<InvoiceLine>> ListLinesAsync(Guid invoiceId, CancellationToken cancellationToken)
        => (await db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == invoiceId).ToListAsync(cancellationToken)).OrderBy(l => l.Position).ToList();

    public async Task<IReadOnlyList<InvoiceLine>> ListLinesForUpdateAsync(Guid invoiceId, CancellationToken cancellationToken)
        => await db.InvoiceLines.Where(l => l.InvoiceId == invoiceId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Payment>> ListPaymentsAsync(Guid invoiceId, CancellationToken cancellationToken)
        => (await db.Payments.AsNoTracking().Where(p => p.InvoiceId == invoiceId).ToListAsync(cancellationToken)).OrderBy(p => p.CreatedAtUtc).ToList();

    public async Task<IReadOnlyList<Invoice>> ListAsync(CancellationToken cancellationToken)
        => await db.Invoices.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<bool> EvaluationDiscountTakenAsync(Guid orderId, Guid exceptInvoiceId, CancellationToken cancellationToken)
    {
        // El dinero se compara en memoria: SQLite (pruebas) no compara decimales en la consulta.
        var others = await db.Invoices.AsNoTracking()
            .Where(i => i.OrderId == orderId && i.Id != exceptInvoiceId && i.Status != InvoiceStatus.Voided).ToListAsync(cancellationToken);
        return others.Any(i => i.EvaluationDiscount > 0);
    }

    public async Task<int> NextNumberAsync(CancellationToken cancellationToken)
    {
        // PostgreSQL: una secuencia, que nunca entrega dos veces el mismo número aunque dos personas emitan a la vez.
        if (db.Database.IsNpgsql())
            return await db.Database.SqlQuery<int>($"""SELECT nextval('"InvoiceNumberSeq"')::int AS "Value" """).SingleAsync(cancellationToken);
        // SQLite (pruebas): una sola conexión a la vez; el índice único cuida el resto.
        return (await db.Invoices.MaxAsync(i => (int?)i.Number, cancellationToken) ?? 0) + 1;
    }

    public async Task<IReadOnlyList<Product>> ListProductsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        => ids.Count == 0 ? [] : await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(cancellationToken);

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException e)
        {
            throw new InvoiceConflictException(e);
        }
    }

    public async Task<Guid?> SaveWithStockAsync(IReadOnlyList<StockChange> changes, CancellationToken cancellationToken)
    {
        if (changes.Count == 0)
        {
            await SaveAsync(cancellationToken);
            return null;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Siempre en el mismo orden: dos facturas con los mismos productos no se esperan una a la otra en círculo.
        foreach (var change in changes.OrderBy(c => c.ProductId))
        {
            var delta = change.Delta;
            // Un solo UPDATE condicionado: descuenta solo si alcanza, sin leer antes, así dos emisiones a la vez nunca dejan la existencia en negativo.
            var rows = await db.Products.Where(p => p.Id == change.ProductId && p.Stock + delta >= 0)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock + delta), cancellationToken);
            if (rows == 0) return change.ProductId; // al salir sin confirmar, la transacción se deshace
        }

        await SaveAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }
}

public sealed class WarrantyStore(FltDbContext db) : IWarrantyStore
{
    public async Task<IReadOnlyList<Warranty>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await db.Warranties.ToListAsync(cancellationToken);
        var missing = Enum.GetValues<InvoiceType>().Where(t => all.All(w => w.Type != t)).ToList();
        if (missing.Count == 0) return all;

        var created = missing.Select(Warranty.CreateEmpty).ToList();
        db.Warranties.AddRange(created);
        try
        {
            // Se guardan ya: si dos personas piden las garantías por primera vez a la vez, la segunda choca con el índice único
            // por tipo; entonces descarta las suyas y lee las que dejó la primera.
            await db.SaveChangesAsync(cancellationToken);
            all.AddRange(created);
        }
        catch (DbUpdateException)
        {
            foreach (var warranty in created) db.Entry(warranty).State = EntityState.Detached;
            all = await db.Warranties.ToListAsync(cancellationToken);
            if (Enum.GetValues<InvoiceType>().Any(t => all.All(w => w.Type != t))) throw;
        }

        return all;
    }

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
