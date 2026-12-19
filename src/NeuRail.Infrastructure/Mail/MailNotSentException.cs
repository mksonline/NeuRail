namespace NeuRail.Infrastructure.Mail;

/// <summary>The mail server couldn't be reached or refused a message; the message says so without server details.</summary>
public sealed class MailNotSentException : Exception
{
    /// <summary>Creates the exception with the standard message.</summary>
    public MailNotSentException()
        : base("The email couldn't be sent. Try again later, or ask the administrator to check the mail settings.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">What went wrong.</param>
    public MailNotSentException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and its cause.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The cause, for the server log.</param>
    public MailNotSentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// A failure for the log without the mail server's text, which often repeats the address: the exception types
    /// and, for an SMTP failure, its status code.
    /// </summary>
    /// <param name="exception">The failure.</param>
    /// <returns>For example <c>MailNotSentException &lt; SmtpFailedRecipientException (MailboxUnavailable)</c>.</returns>
    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var parts = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            parts.Add(current is System.Net.Mail.SmtpException smtp ? $"{current.GetType().Name} ({smtp.StatusCode})" : current.GetType().Name);
        }

        return string.Join(" < ", parts);
    }
}
