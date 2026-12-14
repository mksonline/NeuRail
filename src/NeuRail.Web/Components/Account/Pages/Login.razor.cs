using System.ComponentModel.DataAnnotations;
using NeuRail.Infrastructure.Audit;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Components.Account.Pages;

/// <summary>
/// The sign-in page: a static form, rate-limited, with lockout after 5 wrong passwords and an audit trail. It takes the
/// email or the username (owner decision Q17); an unknown name gets the same answer, as slowly, as a wrong password.
/// </summary>
public sealed partial class Login
{
    [CascadingParameter]
    private HttpContext HttpContext { get; set; } = default!;

    [Inject]
    private AccountService Accounts { get; set; } = default!;

    [Inject]
    private AuditLog Audit { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromForm]
    private LoginInput Input { get; set; } = default!;

    [SupplyParameterFromQuery]
    private string? ReturnUrl { get; set; }

    [SupplyParameterFromQuery(Name = "reset")]
    private string? ResetFlag { get; set; }

    // Set by the Forgot password? page after a reset; the text is fixed, so the address can't carry a message.
    private bool PasswordReset => ResetFlag == "1";

    private string? Error { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized() => Input ??= new();

    private async Task SignInAsync()
    {
        var (result, user) = await Accounts.PasswordSignInAsync(Input.Identifier, Input.Password);
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var type = result.Succeeded ? AuditEventTypes.SignInSucceeded : result.IsLockedOut ? AuditEventTypes.LockedOut : AuditEventTypes.SignInFailed;

        // The matched username, never what was typed: a password typed into the first field must not reach the log.
        await Audit.WriteAsync(new AuditEntry(type, user?.Id, user?.WorkspaceId, user?.UserName ?? "unknown account", ipAddress), HttpContext.RequestAborted);

        if (result.Succeeded)
        {
            // Only paths on this site, so the sign-in page can't be used to send people elsewhere.
            Navigation.NavigateTo(LocalUrl.OrRoot(ReturnUrl), forceLoad: true);
        }
        else
        {
            // A locked account gets the same answer as a wrong password, so the page doesn't tell that the account
            // exists. The page renders again; the password typed must not come back in it.
            Input.Password = string.Empty;
            Error = "Wrong email, username or password.";
        }
    }

    /// <summary>What the sign-in form posts.</summary>
    internal sealed class LoginInput
    {
        /// <summary>The account's email or username.</summary>
        [Required(ErrorMessage = "Enter your email or username.")]
        [StringLength(AccountPages.MaxEmailLength, ErrorMessage = "The email or username is too long.")]
        public string Identifier { get; set; } = string.Empty;

        /// <summary>The password.</summary>
        [Required(ErrorMessage = "Enter your password.")]
        [StringLength(AccountPages.MaxPasswordLength, ErrorMessage = "The password is too long.")]
        public string Password { get; set; } = string.Empty;
    }
}
