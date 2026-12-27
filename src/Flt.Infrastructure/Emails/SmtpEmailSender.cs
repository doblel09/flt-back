using System.Net.Sockets;
using Flt.Application.Emails;
using Flt.Domain;
using Flt.Emails;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Flt.Infrastructure.Emails;

/// <summary>Entrega por SMTP con MailKit: HTML y texto en el mismo mensaje, y el logo incrustado (<c>cid:logo-flt</c>).</summary>
public sealed class SmtpEmailSender(EmailOptions options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task SendAsync(string recipient, RenderedEmail email, CancellationToken cancellationToken = default)
    {
        var message = Build(recipient, email);
        var smtp = options.Smtp;

        try
        {
            using var client = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
            await client.ConnectAsync(smtp.Host, smtp.Port, ToSocketOptions(smtp.Security), cancellationToken);
            if (!string.IsNullOrWhiteSpace(smtp.User))
                await client.AuthenticateAsync(smtp.User, smtp.Password ?? "", cancellationToken);
            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var reason = Classify(exception);
            // Solo el tipo y el mensaje del proveedor: sin credenciales ni el cuerpo del correo.
            logger.LogWarning("No se pudo enviar un correo ({Reason}): {ExceptionType}: {Message}", reason, exception.GetType().Name, exception.Message);
            throw new EmailDeliveryException(reason, "No se pudo entregar el correo al proveedor.", exception);
        }
    }

    private MimeMessage Build(string recipient, RenderedEmail email)
    {
        MailboxAddress to;
        try
        {
            to = MailboxAddress.Parse(recipient);
        }
        catch (ParseException exception)
        {
            throw new EmailDeliveryException(EmailFailureReason.AddressRejected, "La dirección del destinatario no es válida.", exception);
        }

        var from = MailboxAddress.Parse(options.Smtp.From);
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress("FLT Technologies", from.Address));
        message.To.Add(to);
        message.Subject = email.Subject;

        var body = new BodyBuilder { TextBody = email.Text, HtmlBody = email.Html };
        if (email.Html.Contains($"cid:{EmailAssets.LogoContentId}", StringComparison.Ordinal))
        {
            var logo = body.LinkedResources.Add("logo-flt.png", EmailAssets.LogoPng(), ContentType.Parse("image/png"));
            logo.ContentId = EmailAssets.LogoContentId;
        }

        if (email.Attachment is { } attachment)
            body.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.ContentType));

        message.Body = body.ToMessageBody();
        return message;
    }

    private static SecureSocketOptions ToSocketOptions(SmtpSecurity security) => security switch
    {
        SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.None,
    };

    public static EmailFailureReason Classify(Exception exception) => exception switch
    {
        SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted } => EmailFailureReason.AddressRejected,
        SmtpCommandException { StatusCode: SmtpStatusCode.MailboxUnavailable or SmtpStatusCode.UserNotLocalTryAlternatePath or SmtpStatusCode.MailboxNameNotAllowed }
            => EmailFailureReason.AddressRejected,
        AuthenticationException or SslHandshakeException or ServiceNotConnectedException or ServiceNotAuthenticatedException
            or ProtocolException or IOException or SocketException or TimeoutException or OperationCanceledException
            => EmailFailureReason.ProviderUnavailable,
        _ => EmailFailureReason.Unknown,
    };
}
