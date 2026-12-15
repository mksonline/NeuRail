using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Mail;

/// <summary>
/// Sends email with .NET's built-in SMTP client (owner decision Q17, DEC-036): through the configured server, or into
/// the pickup folder when one is set. No package beyond the .NET libraries. The client supports STARTTLS (port 587),
/// not implicit TLS (port 465).
/// </summary>
/// <param name="options">The mail settings.</param>
/// <param name="time">The clock for the send timeout.</param>
public sealed class SmtpMailSender(IOptions<MailOptions> options, TimeProvider time) : IMailSender
{
    /// <summary>How long a send may take before it counts as failed.</summary>
    public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);

    private readonly MailOptions _options = options.Value;

    /// <inheritdoc />
    public bool IsAvailable => !string.IsNullOrWhiteSpace(_options.PickupDirectory) || !string.IsNullOrWhiteSpace(_options.Host);

    /// <inheritdoc />
    public async Task SendAsync(string to, string subject, string body, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(body);
        if (!MailAddresses.TryNormalize(to, out var recipient))
        {
            throw new ArgumentException("Send only to a bare address, such as ada@example.com.", nameof(to));
        }

        if (!IsAvailable)
        {
            throw new InvalidOperationException("Email isn't set up on this server.");
        }

        // MailMessage refuses line breaks in the subject, and the recipient is a bare address, so nothing a user typed
        // can add headers. Quoted-printable keeps plain text readable in a pickup file while carrying any character.
        using var message = new MailMessage(new MailAddress(_options.From), new MailAddress(recipient))
        {
            Subject = subject,
            Body = body,
            BodyEncoding = Encoding.UTF8,
            BodyTransferEncoding = System.Net.Mime.TransferEncoding.QuotedPrintable,
        };
        using var client = CreateClient();

        // SmtpClient's own Timeout covers only the synchronous Send, so the asynchronous send gets a deadline here.
        using var deadline = new CancellationTokenSource(SendTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            await client.SendMailAsync(message, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new MailNotSentException(new MailNotSentException().Message, exception);
        }
        catch (SmtpException exception)
        {
            throw new MailNotSentException(new MailNotSentException().Message, exception);
        }
    }

    // The pickup folder wins when both are set, so a test or development server never sends real mail.
    private SmtpClient CreateClient()
    {
        var client = new SmtpClient();
        if (!string.IsNullOrWhiteSpace(_options.PickupDirectory))
        {
            var folder = Path.GetFullPath(_options.PickupDirectory);
            Directory.CreateDirectory(folder);
            client.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            client.PickupDirectoryLocation = folder;
            return client;
        }

        // SendAsync checked IsAvailable, so without a pickup folder there is a host.
        client.DeliveryMethod = SmtpDeliveryMethod.Network;
        client.Host = _options.Host!;
        client.Port = _options.Port;
        client.EnableSsl = _options.EnableSsl;
        if (!string.IsNullOrEmpty(_options.UserName))
        {
            client.Credentials = new NetworkCredential(_options.UserName, _options.Password);
        }

        return client;
    }
}
