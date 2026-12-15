using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Hosting;

/// <summary>The result of an account change: done (with the account, when it changed), or why not.</summary>
/// <param name="Kind">What it came to.</param>
/// <param name="Errors">The problems per field, for <see cref="AccountOutcomeKind.Invalid"/>.</param>
/// <param name="Account">The account after the change, when the page needs it.</param>
internal sealed record AccountOutcome(AccountOutcomeKind Kind, IDictionary<string, string[]>? Errors = null, AccountDto? Account = null)
{
    /// <summary>Too many wrong passwords or codes.</summary>
    public static AccountOutcome Locked { get; } = new(AccountOutcomeKind.Locked);

    /// <summary>The server can't send email.</summary>
    public static AccountOutcome MailUnavailable { get; } = new(AccountOutcomeKind.MailUnavailable);

    /// <summary>Codes were sent too recently.</summary>
    public static AccountOutcome TooSoon { get; } = new(AccountOutcomeKind.TooSoon);

    /// <summary>The mail server failed.</summary>
    public static AccountOutcome MailFailed { get; } = new(AccountOutcomeKind.MailFailed);

    /// <summary>The change was made.</summary>
    /// <param name="account">The account after it, if the page needs it.</param>
    /// <returns>The outcome.</returns>
    public static AccountOutcome Done(AccountDto? account = null) => new(AccountOutcomeKind.Done, Account: account);

    /// <summary>One field has a problem.</summary>
    /// <param name="field">The field's JSON name, such as <c>code</c>.</param>
    /// <param name="message">What to fix.</param>
    /// <returns>The outcome.</returns>
    public static AccountOutcome Invalid(string field, string message) =>
        new(AccountOutcomeKind.Invalid, new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>Several fields have problems.</summary>
    /// <param name="errors">The problems per field.</param>
    /// <returns>The outcome.</returns>
    public static AccountOutcome Invalid(IDictionary<string, string[]> errors) => new(AccountOutcomeKind.Invalid, errors);
}
