using Microsoft.AspNetCore.Identity;

namespace Flowchemy.Infrastructure.Data;

/// <summary>
/// A Flowchemy account: an ASP.NET Core Identity user with its workspace (one per user in Iteration 1) and its profile
/// (owner decision Q17). The user name is a sign-in name of its own; the email, phone number and their confirmation
/// flags are Identity's.
/// </summary>
public sealed class FlowchemyUser : IdentityUser
{
    /// <summary>The longest preferences document the database keeps.</summary>
    public const int MaxPreferencesLength = 2048;

    /// <summary>The longest full name the profile keeps.</summary>
    public const int MaxFullNameLength = 100;

    /// <summary>The user's workspace.</summary>
    public Guid WorkspaceId { get; set; }

    /// <summary>
    /// The user's preferences, such as the theme, as a small JSON document, or <see langword="null"/> for the defaults.
    /// The web app owns its shape and checks it; the database only keeps the text (DEC-028).
    /// </summary>
    public string? Preferences { get; set; }

    /// <summary>The user's full name as they want it shown, or <see langword="null"/> (Q17).</summary>
    public string? FullName { get; set; }

    /// <summary>
    /// The user's date of birth, or <see langword="null"/>. Personal data: only the user sees it, and it never reaches
    /// logs, audit entries or exports (DEC-038).
    /// </summary>
    public DateOnly? DateOfBirth { get; set; }

    /// <summary>
    /// Whether the account is the administrator: the account created at first-run setup (DEC-033). Only the
    /// administrator adds, edits or test-runs tools and sees the Environment page.
    /// </summary>
    public bool IsAdministrator { get; set; }
}
