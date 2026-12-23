using System.Net.Sockets;
using Flt.Domain;
using Flt.Infrastructure.Emails;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Flt.UnitTests.Emails;

/// <summary>Qué le decimos a la persona según lo que respondió el proveedor.</summary>
public class SmtpFailureClassificationTests
{
    [Fact]
    public void A_recipient_the_server_does_not_accept_is_a_rejected_address()
        => Assert.Equal(EmailFailureReason.AddressRejected, SmtpEmailSender.Classify(
            new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, new MailboxAddress("", "nadie@example.com"), "550 no such user")));

    [Theory]
    [InlineData(SmtpStatusCode.MailboxUnavailable)]
    [InlineData(SmtpStatusCode.UserNotLocalTryAlternatePath)]
    [InlineData(SmtpStatusCode.MailboxNameNotAllowed)]
    public void A_mailbox_error_from_the_server_is_a_rejected_address(SmtpStatusCode status)
        => Assert.Equal(EmailFailureReason.AddressRejected, SmtpEmailSender.Classify(
            new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, status, "error")));

    [Fact]
    public void Wrong_credentials_or_no_connection_are_a_provider_that_did_not_answer()
    {
        Assert.Equal(EmailFailureReason.ProviderUnavailable, SmtpEmailSender.Classify(new AuthenticationException("535")));
        Assert.Equal(EmailFailureReason.ProviderUnavailable, SmtpEmailSender.Classify(new SocketException()));
        Assert.Equal(EmailFailureReason.ProviderUnavailable, SmtpEmailSender.Classify(new TimeoutException()));
        Assert.Equal(EmailFailureReason.ProviderUnavailable, SmtpEmailSender.Classify(new IOException()));
        Assert.Equal(EmailFailureReason.ProviderUnavailable, SmtpEmailSender.Classify(new ServiceNotConnectedException()));
    }

    [Fact]
    public void Anything_else_is_unknown()
        => Assert.Equal(EmailFailureReason.Unknown, SmtpEmailSender.Classify(new InvalidOperationException("boom")));
}
