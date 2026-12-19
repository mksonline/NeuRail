namespace NeuRail.Web.Hosting;

/// <summary>
/// The paths and input limits of the account pages, shared by the pages, the cookie options, the first-run middleware
/// and the sign-out endpoint. The <c>@page</c> directives repeat the paths because Razor needs literals there.
/// </summary>
internal static class AccountPages
{
    /// <summary>First-run setup; it exists only while there are no accounts.</summary>
    public const string SetupPath = "/setup";

    /// <summary>The sign-in page.</summary>
    public const string LoginPath = "/account/login";

    /// <summary>The sign-out endpoint (a form post).</summary>
    public const string LogoutPath = "/account/logout";

    /// <summary>The page shown while an account is locked out.</summary>
    public const string LockoutPath = "/account/lockout";

    /// <summary>The page shown when a signed-in user may not see a page.</summary>
    public const string AccessDeniedPath = "/account/access-denied";

    /// <summary>The longest email the account forms accept, as in Identity's default schema.</summary>
    public const int MaxEmailLength = 256;

    /// <summary>The longest password the account forms accept; long passphrases fit, megabyte-sized posts don't.</summary>
    public const int MaxPasswordLength = 256;
}
