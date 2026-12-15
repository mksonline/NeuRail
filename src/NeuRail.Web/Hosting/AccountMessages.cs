using System.Globalization;
using NeuRail.Infrastructure.Accounts;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The texts of account email (DEC-037): fixed wording with only the code, a time or a masked address in it; never a
/// username, a full name, typed text or a link with a code.
/// </summary>
internal static class AccountMessages
{
    private static string Minutes => ((int)AccountCodeStore.Lifetime.TotalMinutes).ToString(CultureInfo.InvariantCulture);

    /// <summary>The message that carries a code.</summary>
    /// <param name="purpose">What the code is for, one of <see cref="AccountCodePurposes"/> (an email change may carry its address).</param>
    /// <param name="code">The 6-digit code.</param>
    /// <returns>The subject and the text.</returns>
    public static (string Subject, string Body) Code(string purpose, string code) => AccountCodePurposes.KindOf(purpose) switch
    {
        AccountCodePurposes.ResetPassword => (
            "Your NeuRail password reset code",
            $"Use this code to reset your NeuRail password: {code}\n\nIt works for {Minutes} minutes. If you didn't ask for it, ignore this email: your password stays as it is.\n"),
        AccountCodePurposes.ConfirmEmail => (
            "Confirm your email for NeuRail",
            $"Use this code to confirm your email in NeuRail: {code}\n\nIt works for {Minutes} minutes. If you didn't ask for it, ignore this email.\n"),
        _ => (
            "Confirm your new email for NeuRail",
            $"Use this code to make this your NeuRail email: {code}\n\nIt works for {Minutes} minutes. If you didn't ask for it, ignore this email: nothing changes.\n"),
    };

    /// <summary>The notice after a password change or reset.</summary>
    /// <param name="when">When it changed.</param>
    /// <returns>The subject and the text.</returns>
    public static (string Subject, string Body) PasswordChanged(DateTimeOffset when) => (
        "Your NeuRail password changed",
        $"The password of your NeuRail account changed on {Utc(when)}.\n\nIf this wasn't you, reset it from the sign-in page right away, or ask your administrator.\n");

    /// <summary>The notice after a username change.</summary>
    /// <param name="when">When it changed.</param>
    /// <returns>The subject and the text.</returns>
    public static (string Subject, string Body) UserNameChanged(DateTimeOffset when) => (
        "Your NeuRail username changed",
        $"The username of your NeuRail account changed on {Utc(when)}. Your email still signs in.\n\nIf this wasn't you, reset your password from the sign-in page right away, or ask your administrator.\n");

    /// <summary>The notice to the old address after the account moved to another email.</summary>
    /// <param name="newEmail">The new address, masked in the text.</param>
    /// <param name="when">When it changed.</param>
    /// <returns>The subject and the text.</returns>
    public static (string Subject, string Body) EmailChanged(string newEmail, DateTimeOffset when) => (
        "Your NeuRail email changed",
        $"The email of your NeuRail account changed to {AccountRules.Mask(newEmail)} on {Utc(when)}.\n\nIf this wasn't you, ask your administrator right away.\n");

    private static string Utc(DateTimeOffset when) =>
        when.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
}
