namespace NeuRail.Infrastructure.Mail;

/// <summary>Sends plain-text email, such as account codes (DEC-036).</summary>
public interface IMailSender
{
    /// <summary>Whether this server can send email at all; when it can't, pages explain that instead of offering codes.</summary>
    bool IsAvailable { get; }

    /// <summary>Sends a plain-text message.</summary>
    /// <param name="to">The recipient's address, already checked.</param>
    /// <param name="subject">The subject, one line.</param>
    /// <param name="body">The text.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>A task that completes when the server accepted the message, or it was written to the pickup folder.</returns>
    /// <exception cref="InvalidOperationException">Email isn't available.</exception>
    /// <exception cref="MailNotSentException">The mail server couldn't be reached or refused the message.</exception>
    Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken);
}
