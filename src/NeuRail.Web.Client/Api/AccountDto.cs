namespace NeuRail.Web.Client.Api;

/// <summary>The signed-in user's account, as the Security and Profile pages show it (owner decision Q17).</summary>
/// <param name="UserName">The sign-in name. An account from before user names existed still has its email here.</param>
/// <param name="HasUserName">Whether the account has a user name of its own, rather than its email.</param>
/// <param name="Email">The email codes go to.</param>
/// <param name="EmailConfirmed">Whether a code proved the email; codes go only to a confirmed email.</param>
/// <param name="FullName">The full name, if given.</param>
/// <param name="PhoneNumber">The phone number, if given; codes by text message come later.</param>
/// <param name="DateOfBirth">The date of birth, if given.</param>
/// <param name="MailAvailable">Whether this server can send email at all.</param>
public sealed record AccountDto(
    string UserName,
    bool HasUserName,
    string? Email,
    bool EmailConfirmed,
    string? FullName,
    string? PhoneNumber,
    DateOnly? DateOfBirth,
    bool MailAvailable);
