namespace NeuRail.Infrastructure.Mail;

/// <summary>
/// How NeuRail sends email (configuration <c>Flowchemy:Mail</c>), such as the codes that confirm an address or reset
/// a password (owner decision Q17, DEC-036). With neither <see cref="Host"/> nor <see cref="PickupDirectory"/> set,
/// email isn't available and the pages say so.
/// </summary>
public sealed class MailOptions
{
    /// <summary>The SMTP server's host name. Mail goes out through it when it is set.</summary>
    public string? Host { get; set; }

    /// <summary>The SMTP port; 587, the submission port with STARTTLS, by default.</summary>
    public int Port { get; set; } = 587;

    /// <summary>Whether the connection is encrypted with STARTTLS; on by default.</summary>
    public bool EnableSsl { get; set; } = true;

    /// <summary>The SMTP account, if the server needs one.</summary>
    public string? UserName { get; set; }

    /// <summary>
    /// The SMTP account's password. Set it through an environment variable (<c>Flowchemy__Mail__Password</c>) or user
    /// secrets, never in a file under version control; NeuRail never logs it or sends it to the browser.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>The sender, such as <c>NeuRail &lt;no-reply@example.com&gt;</c>.</summary>
    public string From { get; set; } = "NeuRail <no-reply@neurail.invalid>";

    /// <summary>
    /// A folder that receives each message as an <c>.eml</c> file instead of sending it. Development uses
    /// <c>App_Data/mail</c> when no <see cref="Host"/> is set, so codes can be read without a mail server.
    /// </summary>
    public string? PickupDirectory { get; set; }
}
