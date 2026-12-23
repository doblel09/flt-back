using Flt.Application.Orders;
using Flt.Domain.Orders;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Orders;

public sealed class PaymentProofStore(FltDbContext db) : IPaymentProofStore
{
    public void Add(PaymentProof proof) => db.PaymentProofs.Add(proof);

    public void Remove(PaymentProof proof) => db.PaymentProofs.Remove(proof);

    public Task<PaymentProof?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken) => db.PaymentProofs.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<PaymentProof?> FindPendingForUpdateAsync(Guid orderId, CancellationToken cancellationToken)
        => db.PaymentProofs.FirstOrDefaultAsync(p => p.OrderId == orderId && p.Status == ProofStatus.PendingReview, cancellationToken);

    public async Task<PaymentProof?> FindLatestAsync(Guid orderId, CancellationToken cancellationToken)
    {
        // El que cuenta: el pendiente, si no el aprobado y, si no, el último rechazado (la fecha puede coincidir, el estado no).
        var all = await db.PaymentProofs.AsNoTracking().Where(p => p.OrderId == orderId).ToListAsync(cancellationToken);
        return all.FirstOrDefault(p => p.Status == ProofStatus.PendingReview) ?? all.FirstOrDefault(p => p.Status == ProofStatus.Approved) ?? all.MaxBy(p => p.UploadedAtUtc);
    }

    public Task<bool> HasApprovedAsync(Guid orderId, CancellationToken cancellationToken)
        => db.PaymentProofs.AsNoTracking().AnyAsync(p => p.OrderId == orderId && p.Status == ProofStatus.Approved, cancellationToken);

    public async Task<IReadOnlyList<PaymentProof>> ListByOrderForUpdateAsync(Guid orderId, CancellationToken cancellationToken)
        => await db.PaymentProofs.Where(p => p.OrderId == orderId).ToListAsync(cancellationToken);

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception e) when (e is DbUpdateConcurrencyException or DbUpdateException)
        {
            // El estado y los índices únicos (un pendiente, un aprobado, un pago por comprobante) deciden quién gana cuando dos peticiones coinciden.
            throw new ProofConflictException(e);
        }
    }
}
