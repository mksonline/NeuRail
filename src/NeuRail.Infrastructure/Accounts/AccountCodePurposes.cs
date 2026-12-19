namespace NeuRail.Infrastructure.Accounts;

/// <summary>
/// The purposes of account codes, as ASP.NET Core Identity names them. An email change's purpose ends with the new
/// address (<c>ChangeEmail:new@example.com</c>); the code store keeps one code per purpose kind, the part before the
/// colon.
/// </summary>
public static class AccountCodePurposes
{
    /// <summary>Resetting the password (Identity's <c>ResetPassword</c>).</summary>
    public const string ResetPassword = "ResetPassword";

    /// <summary>Confirming the current email (Identity's <c>EmailConfirmation</c>).</summary>
    public const string ConfirmEmail = "EmailConfirmation";

    /// <summary>Moving to a new email (Identity's <c>ChangeEmail</c>, followed by the new address).</summary>
    public const string ChangeEmail = "ChangeEmail";

    /// <summary>The purpose kind: the part of <paramref name="purpose"/> before any colon.</summary>
    /// <param name="purpose">A purpose, such as <c>ChangeEmail:new@example.com</c>.</param>
    /// <returns>The kind, such as <c>ChangeEmail</c>.</returns>
    public static string KindOf(string purpose)
    {
        ArgumentNullException.ThrowIfNull(purpose);
        var colon = purpose.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? purpose : purpose[..colon];
    }
}
