using System.ComponentModel.DataAnnotations;
using NeuRail.Infrastructure.Mail;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Components.Account.Pages;

/// <summary>
/// Forgot password? (R1.45): one static page in two steps. First the email or username; the code goes out from the
/// mail queue, so the page answers the same way, equally fast, whether or not an account matches. Then the code and a
/// new password; every failure gives the same message, and a success leads back to sign-in.
/// </summary>
public sealed partial class ForgotPassword
{
    [CascadingParameter]
    private HttpContext HttpContext { get; set; } = default!;

    [Inject]
    private AccountService Accounts { get; set; } = default!;

    [Inject]
    private IMailSender Mail { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromForm(FormName = "forgot")]
    private IdentifierInput Request { get; set; } = default!;

    [SupplyParameterFromForm(FormName = "reset")]
    private ResetInput Reset { get; set; } = default!;

    [SupplyParameterFromForm(FormName = "resend")]
    private IdentifierInput Resend { get; set; } = default!;

    private bool MailAvailable => Mail.IsAvailable;

    // The second step shows once a code was asked for, and again after a reset attempt.
    private bool CodeStep { get; set; }

    private string? Error { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Request ??= new();
        Resend ??= new();
        Reset ??= new();
        CodeStep = Reset.Identifier.Length > 0 || Resend.Identifier.Length > 0;
    }

    private void SendCode() => AskForCode(Request.Identifier);

    private void SendAgain() => AskForCode(Resend.Identifier);

    private void AskForCode(string identifier)
    {
        Accounts.RequestPasswordReset(identifier);
        (CodeStep, Reset.Identifier, Resend.Identifier) = (true, identifier, identifier);
    }

    private async Task ResetAsync()
    {
        Resend.Identifier = Reset.Identifier;
        if (await Accounts.ResetPasswordWithCodeAsync(Reset.Identifier, Reset.Code, Reset.NewPassword, HttpContext.RequestAborted))
        {
            Navigation.NavigateTo("account/login?reset=1", forceLoad: true);
            return;
        }

        Reset.Code = string.Empty;
        ForgetPasswords();
        Error = "That didn't work: the code is wrong or has expired, or this account can't get codes yet. Check the code, or send a new one.";
    }

    // The page renders again after a refused form; what was typed in the password fields must not come back in it.
    private void ForgetPasswords() => (Reset.NewPassword, Reset.ConfirmPassword) = (string.Empty, string.Empty);

    /// <summary>The email or username a code is asked for.</summary>
    internal sealed class IdentifierInput
    {
        /// <summary>The account's email or username.</summary>
        [Required(ErrorMessage = "Enter your email or username.")]
        [StringLength(AccountPages.MaxEmailLength, ErrorMessage = "The email or username is too long.")]
        public string Identifier { get; set; } = string.Empty;
    }

    /// <summary>The code and the new password.</summary>
    internal sealed class ResetInput
    {
        /// <summary>The account's email or username, carried from the first step.</summary>
        [Required(ErrorMessage = "Start again with your email or username.")]
        [StringLength(AccountPages.MaxEmailLength)]
        public string Identifier { get; set; } = string.Empty;

        /// <summary>The code from the email.</summary>
        [Required(ErrorMessage = "Enter the code from the email.")]
        [StringLength(16, ErrorMessage = "The code has 6 digits.")]
        public string Code { get; set; } = string.Empty;

        /// <summary>The new password.</summary>
        [Required(ErrorMessage = "Enter a new password.")]
        [StringLength(AccountPages.MaxPasswordLength, MinimumLength = AccountRules.MinPasswordLength, ErrorMessage = "Use 12 characters or more.")]
        public string NewPassword { get; set; } = string.Empty;

        /// <summary>The new password again.</summary>
        [Compare(nameof(NewPassword), ErrorMessage = "The new passwords don't match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
