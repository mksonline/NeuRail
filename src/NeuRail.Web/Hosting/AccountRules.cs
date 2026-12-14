using System.Text.RegularExpressions;
using NeuRail.Infrastructure.Data;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The rules for account fields (owner decision Q17, R1.43, R1.44), shared by the account API and the account pages.
/// Each check returns the message to show, or <see langword="null"/> when the value is fine.
/// </summary>
internal static partial class AccountRules
{
    /// <summary>The shortest username.</summary>
    public const int MinUserNameLength = 3;

    /// <summary>The longest username.</summary>
    public const int MaxUserNameLength = 64;

    /// <summary>The shortest password (R1.6).</summary>
    public const int MinPasswordLength = 12;

    /// <summary>The longest phone number.</summary>
    public const int MaxPhoneLength = 32;

    /// <summary>The earliest date of birth the profile takes.</summary>
    public static readonly DateOnly EarliestBirthDate = new(1900, 1, 1);

    /// <summary>
    /// Whether an account has a username of its own. Accounts from before usernames existed have their email there;
    /// a new username can't contain <c>@</c>, so a sign-in with <c>@</c> always means an email.
    /// </summary>
    /// <param name="userName">The stored username.</param>
    /// <returns><see langword="true"/> when it isn't an email.</returns>
    public static bool HasUserName(string? userName) => userName is not null && !userName.Contains('@', StringComparison.Ordinal);

    /// <summary>Checks a new username: 3 to 64 ASCII letters, digits, dots, hyphens or underscores.</summary>
    /// <param name="userName">The new username.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static string? UserNameProblem(string? userName) =>
        userName is not null && UserNamePattern().IsMatch(userName) ? null : "Use 3 to 64 letters, digits, dots, hyphens or underscores.";

    /// <summary>Checks a new password: 12 characters or more, and not too long to post.</summary>
    /// <param name="password">The new password.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static string? PasswordProblem(string? password) => password switch
    {
        null or { Length: < MinPasswordLength } => "Use 12 characters or more.",
        { Length: > AccountPages.MaxPasswordLength } => "The password is too long.",
        _ => null,
    };

    /// <summary>Checks a full name.</summary>
    /// <param name="fullName">The trimmed full name, or <see langword="null"/>.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static string? FullNameProblem(string? fullName) =>
        fullName is null || fullName.Length <= NeuRailUser.MaxFullNameLength ? null : "Keep the full name to 100 characters.";

    /// <summary>Checks a phone number: digits, spaces and <c>+ ( ) -</c>, at most 32 characters.</summary>
    /// <param name="phoneNumber">The trimmed phone number, or <see langword="null"/>.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static string? PhoneProblem(string? phoneNumber) =>
        phoneNumber is null || PhonePattern().IsMatch(phoneNumber) ? null : "Use digits, spaces and + ( ) -, at most 32 characters.";

    /// <summary>Checks a date of birth: from 1900 to today.</summary>
    /// <param name="dateOfBirth">The date, or <see langword="null"/>.</param>
    /// <param name="today">Today's date.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    public static string? DateOfBirthProblem(DateOnly? dateOfBirth, DateOnly today) =>
        dateOfBirth is null || (dateOfBirth >= EarliestBirthDate && dateOfBirth <= today) ? null : "Use a date from 1900 to today.";

    /// <summary>Trims optional text; empty text means none.</summary>
    /// <param name="text">The text as typed.</param>
    /// <returns>The trimmed text, or <see langword="null"/>.</returns>
    public static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// An address shown in a notice to another address: the first character, then dots, then the domain, so the notice
    /// says where the account went without handing the whole address to whoever reads the old mailbox.
    /// </summary>
    /// <param name="email">The address.</param>
    /// <returns>The masked address, such as <c>a•••@example.com</c>.</returns>
    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        return at <= 0 ? "•••" : string.Concat(email.AsSpan(0, 1), "•••", email.AsSpan(at));
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{3,64}$")]
    private static partial Regex UserNamePattern();

    [GeneratedRegex(@"^\+?[0-9 ()\-]{3,32}$")]
    private static partial Regex PhonePattern();
}
