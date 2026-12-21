using System.ComponentModel.DataAnnotations;
using NeuRail.Web.Hosting;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Components.Account.Pages;

/// <summary>First-run setup: creates the administrator account. The page only exists while there are no accounts.</summary>
public sealed partial class Setup
{
    [CascadingParameter]
    private HttpContext HttpContext { get; set; } = default!;

    [Inject]
    private SetupService SetupService { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromForm]
    private SetupInput Input { get; set; } = default!;

    private IReadOnlyList<string> Errors { get; set; } = [];

    /// <inheritdoc />
    protected override void OnInitialized() => Input ??= new();

    private async Task CreateAsync()
    {
        var result = await SetupService.CreateAdminAsync(
            Input.Email, Input.Password, HttpContext.Connection.RemoteIpAddress?.ToString(), HttpContext.RequestAborted);
        if (result.Succeeded)
        {
            Navigation.NavigateTo("/", forceLoad: true);
            return;
        }

        Errors = [.. result.Errors.Select(error => error.Description)];
    }

    /// <summary>What the setup form posts.</summary>
    internal sealed class SetupInput
    {
        /// <summary>The administrator's email, also the sign-in name.</summary>
        [Required(ErrorMessage = "Enter an email.")]
        [StringLength(AccountPages.MaxEmailLength, ErrorMessage = "The email is too long.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        public string Email { get; set; } = string.Empty;

        /// <summary>The password.</summary>
        [Required(ErrorMessage = "Enter a password.")]
        [StringLength(AccountPages.MaxPasswordLength, ErrorMessage = "The password is too long.")]
        public string Password { get; set; } = string.Empty;

        /// <summary>The password again.</summary>
        [StringLength(AccountPages.MaxPasswordLength, ErrorMessage = "The password is too long.")]
        [Compare(nameof(Password), ErrorMessage = "The passwords don't match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
