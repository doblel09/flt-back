using Flt.Application.Auth;
using Flt.Application.Emails;
using Flt.Application.Passwords;
using Flt.Domain;

namespace Flt.Infrastructure.Passwords;

/// <summary>«Crea tu contraseña»: el enlace se genera aquí, al enviar, y nunca se guarda.</summary>
public sealed class CreatePasswordModelProvider(IPasswordAccounts accounts, WebOptions web, AuthOptions auth) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.CreatePassword;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var account = await accounts.FindActiveByIdAsync(email.ReferenceId, cancellationToken)
            ?? throw new InvalidOperationException("La cuenta ya no existe o está inactiva.");
        var token = await accounts.CreateLinkTokenAsync(account.Id, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo generar el enlace.");

        return new CreatePasswordModel
        {
            Name = account.Name,
            Link = $"{web.Root}/acceso/contrasena#{token}",
            ValidFor = auth.PasswordLink.Lifetime,
        };
    }
}

/// <summary>«Tu contraseña cambió»: la hora es la del cambio, que es cuando se puso el aviso en la cola.</summary>
public sealed class PasswordChangedModelProvider(IPasswordAccounts accounts) : IEmailModelProvider
{
    public EmailTemplate Template => EmailTemplate.PasswordChanged;

    public async Task<IEmailModel> BuildAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
        => new PasswordChangedModel
        {
            Name = await accounts.FindNameAsync(email.ReferenceId, cancellationToken),
            ChangedAt = email.CreatedAt,
        };
}
