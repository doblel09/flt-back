using Flt.Application.Notices;
using Flt.Domain.Notices;
using Flt.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flt.Infrastructure.Notices;

public sealed class OrderNoticeStore(FltDbContext db) : IOrderNoticeStore
{
    public Task<OrderNotice?> FindByOrderAsync(Guid orderId, CancellationToken cancellationToken)
        => db.OrderNotices.AsNoTracking().FirstOrDefaultAsync(n => n.OrderId == orderId, cancellationToken);

    public async Task<IReadOnlyList<OrderNotice>> ListDueForUpdateAsync(DateTime nowUtc, int take, CancellationToken cancellationToken)
        => await db.OrderNotices.Where(n => n.Status == NoticeStatus.Pending && n.NextAttemptAtUtc <= nowUtc).OrderBy(n => n.NextAttemptAtUtc).Take(Math.Max(1, take)).ToListAsync(cancellationToken);

    public async Task<bool> TryClaimAsync(Guid noticeId, DateTime expectedNextAttemptAtUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken)
        => await db.OrderNotices.Where(n => n.Id == noticeId && n.Status == NoticeStatus.Pending && n.NextAttemptAtUtc == expectedNextAttemptAtUtc)
               .ExecuteUpdateAsync(s => s.SetProperty(n => n.NextAttemptAtUtc, leaseUntilUtc), cancellationToken) == 1;

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
