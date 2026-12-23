using Flt.Application.Auth;
using Flt.Application.Common;
using Flt.Application.Emails;
using Flt.Domain;

namespace Flt.Application.Passwords;

public sealed class PasswordService(
    IPasswordAccounts accounts, IEmailQueue queue, IOutgoingEmailStore emails, IClock clock, AuthOptions options) : IPasswordService
{
    public async Task RequestLinkAsync(string? email, CancellationToken cancellationToken)
    {
        var address = email?.Trim();
        if (string.IsNullOrEmpty(address)) return;

        var account = await accounts.FindActiveByEmailAsync(address, cancellationToken);
        if (account is null) return;

        // Cuenta de las solicitudes de la última hora: pasado el límite no se envía nada y la respuesta es la misma.
        var since = clock.UtcNow - TimeSpan.FromHours(1);
        var recent = await emails.CountSinceAsync(EmailTemplate.CreatePassword, account.Id, since, cancellationToken);
        if (recent >= options.PasswordLink.MaxPerHour) return;

        await queue.EnqueueAsync(EmailTemplate.CreatePassword, account.Email, EmailReferenceType.User, account.Id, cancellationToken);
    }

    public async Task<PasswordResult> SetPasswordAsync(SetPasswordRequest request, CancellationToken cancellationToken)
    {
        if (!string.Equals(request.NewPassword, request.ConfirmPassword, StringComparison.Ordinal))
            return PasswordResult.PasswordsDoNotMatch;

        var (status, account) = await accounts.ResetPasswordAsync(request.Token, request.NewPassword, cancellationToken);
        switch (status)
        {
            case PasswordResetStatus.WeakPassword: return PasswordResult.WeakPassword;
            case PasswordResetStatus.InvalidLink: return PasswordResult.InvalidLink;
        }

        // Aviso de que la contraseña cambió (sale por la cola, con la hora de ahora).
        await queue.EnqueueAsync(EmailTemplate.PasswordChanged, account!.Email, EmailReferenceType.User, account.Id, cancellationToken);
        return PasswordResult.Ok;
    }
}
