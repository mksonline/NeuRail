namespace NeuRail.Web.Hosting;

/// <summary>What an account change came to; the account API turns it into a status code.</summary>
internal enum AccountOutcomeKind
{
    /// <summary>The change was made.</summary>
    Done,

    /// <summary>A field has a problem, such as a wrong code or current password.</summary>
    Invalid,

    /// <summary>Too many wrong passwords or codes: the account is locked for 15 minutes.</summary>
    Locked,

    /// <summary>This server can't send email.</summary>
    MailUnavailable,

    /// <summary>A code was sent a moment ago, or five in the last hour.</summary>
    TooSoon,

    /// <summary>The mail server couldn't be reached or refused the message.</summary>
    MailFailed,
}
