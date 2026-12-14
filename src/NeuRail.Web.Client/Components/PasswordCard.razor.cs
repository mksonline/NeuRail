using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// The Security page's Password card (R1.43): a new password, confirmed with the current one or with a 6-digit code
/// sent to the confirmed email. One set of new-password fields, so password managers see one change.
/// </summary>
public sealed partial class PasswordCard
{
    /// <summary>How the user proves it's them.</summary>
    private enum PasswordProof
    {
        /// <summary>The current password.</summary>
        CurrentPassword,

        /// <summary>A code sent to the confirmed email.</summary>
        EmailCode,
    }

    /// <summary>The account as the page loaded it.</summary>
    [Parameter]
    [EditorRequired]
    public AccountDto Account { get; set; } = default!;

    private PasswordProof Proof { get; set; } = PasswordProof.CurrentPassword;

    private string CurrentPassword { get; set; } = string.Empty;

    private string Code { get; set; } = string.Empty;

    private string NewPassword { get; set; } = string.Empty;

    private string ConfirmPassword { get; set; } = string.Empty;

    private bool CodeSent { get; set; }

    private bool Changed { get; set; }

    // Why codes can't be used, or null when they can.
    private string? CodesUnavailable =>
        !Account.MailAvailable ? "This server can't send email yet, so it can't send you a code."
        : !Account.EmailConfirmed ? "Codes go only to a confirmed email: confirm yours under Profile."
        : null;

    private bool CanSave =>
        NewPassword.Length > 0 && ConfirmPassword.Length > 0
        && (Proof == PasswordProof.CurrentPassword ? CurrentPassword.Length > 0 : CodeSent && Code.Trim().Length > 0);

    /// <inheritdoc />
    /// <remarks>The card has nothing to load: the page passes the account, and the card's messages stay.</remarks>
    protected override Task OnParametersSetAsync() => Task.CompletedTask;

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private void ChooseProof(PasswordProof proof)
    {
        Proof = proof;
        ClearProblems();
        Error = null;
    }

    private Task SendCodeAsync() => RunFormAsync(async () =>
    {
        await Api.SendPasswordCodeAsync(PageToken);
        CodeSent = true;
    }, "code");

    private Task SaveAsync()
    {
        Changed = false;
        if (NewPassword != ConfirmPassword)
        {
            Problems = new Dictionary<string, string[]> { ["confirmPassword"] = ["The new passwords don't match."] };
            return Task.CompletedTask;
        }

        return RunFormAsync(async () =>
        {
            if (Proof == PasswordProof.CurrentPassword)
            {
                await Api.ChangePasswordAsync(new PasswordChangeDto(CurrentPassword, NewPassword), PageToken);
            }
            else
            {
                await Api.ResetPasswordAsync(new PasswordResetDto(Code, NewPassword), PageToken);
            }

            (CurrentPassword, Code, NewPassword, ConfirmPassword, CodeSent, Changed) = (string.Empty, string.Empty, string.Empty, string.Empty, false, true);
        }, Proof == PasswordProof.CurrentPassword ? "currentPassword" : "code", "newPassword", "confirmPassword");
    }
}
