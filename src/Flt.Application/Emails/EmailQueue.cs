using Flt.Application.Common;
using Flt.Domain;

namespace Flt.Application.Emails;

public sealed class EmailQueue(IOutgoingEmailStore store, IClock clock) : IEmailQueue
{
    public async Task<Guid> EnqueueAsync(EmailTemplate template, string recipient, EmailReferenceType referenceType, Guid referenceId,
        CancellationToken cancellationToken = default)
    {
        var email = OutgoingEmail.Queue(template, recipient, referenceType, referenceId, clock.UtcNow);
        await store.AddAsync(email, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);
        return email.Id;
    }
}
