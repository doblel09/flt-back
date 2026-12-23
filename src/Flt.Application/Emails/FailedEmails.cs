using Flt.Domain;

namespace Flt.Application.Emails;

/// <summary>Un correo que ya no se volverá a intentar. El motivo es una frase para la persona, no el error técnico.</summary>
public sealed record FailedEmailDto(Guid Id, string Template, string Recipient, string Reason, int Attempts, DateTimeOffset LastAttemptAt);

public static class EmailFailureMessages
{
    public static string For(EmailFailureReason? reason) => reason switch
    {
        EmailFailureReason.ProviderUnavailable => "El servidor de correo no respondió",
        EmailFailureReason.AddressRejected => "La dirección no existe",
        EmailFailureReason.MissingData => "Faltó un dato para armar el correo",
        _ => "No se pudo enviar el correo",
    };
}

public interface IFailedEmailsService
{
    /// <summary>Los más recientes primero, hasta <see cref="Limit"/>.</summary>
    Task<IReadOnlyList<FailedEmailDto>> GetAsync(CancellationToken cancellationToken = default);

    const int Limit = 50;
}

public sealed class FailedEmailsService(IOutgoingEmailStore store) : IFailedEmailsService
{
    public async Task<IReadOnlyList<FailedEmailDto>> GetAsync(CancellationToken cancellationToken = default)
    {
        var failed = await store.ListFailedAsync(IFailedEmailsService.Limit, cancellationToken);
        return failed
            .Select(e => new FailedEmailDto(e.Id, e.Template.ToString(), e.Recipient, EmailFailureMessages.For(e.FailureReason), e.Attempts, e.LastAttemptAt ?? e.CreatedAt))
            .ToList();
    }
}
