using System.Net.Mail;
using NeuRail.Infrastructure.Mail;

namespace NeuRail.Infrastructure.Tests.Mail;

public sealed class MailNotSentExceptionTests
{
    [Fact]
    public void Describe_SmtpFailure_NamesTheTypesAndStatusButNotTheServersText()
    {
        var failure = new MailNotSentException(
            "The email couldn't be sent.",
            new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, "ada@example.com", "5.1.1 <ada@example.com>: Recipient address rejected"));

        var text = MailNotSentException.Describe(failure);

        Assert.Equal("MailNotSentException < SmtpFailedRecipientException (MailboxUnavailable)", text);
    }

    [Fact]
    public void Describe_OtherFailure_NamesItsType() =>
        Assert.Equal("TimeoutException", MailNotSentException.Describe(new TimeoutException("mail.internal:25")));
}
