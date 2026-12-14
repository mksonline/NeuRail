using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// The Security page's Username card (R1.43): a sign-in name of its own, changed after the current password. The page
/// loads again afterwards, so the settings menu shows the new name.
/// </summary>
public sealed partial class UserNameCard
{
    /// <summary>The account as the page loaded it.</summary>
    [Parameter]
    [EditorRequired]
    public AccountDto Account { get; set; } = default!;

    /// <summary>Whether the page loaded right after a change, to say so.</summary>
    [Parameter]
    public bool Saved { get; set; }

    private string UserName { get; set; } = string.Empty;

    private string CurrentPassword { get; set; } = string.Empty;

    private bool CanSave => UserName.Trim().Length > 0 && CurrentPassword.Length > 0 && UserName.Trim() != Account.UserName;

    /// <inheritdoc />
    protected override void OnInitialized() => UserName = Account.HasUserName ? Account.UserName : string.Empty;

    /// <inheritdoc />
    /// <remarks>The card has nothing to load: the page passes the account, and the card's messages stay.</remarks>
    protected override Task OnParametersSetAsync() => Task.CompletedTask;

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private Task SaveAsync() => RunFormAsync(async () =>
    {
        await Api.ChangeUserNameAsync(new UserNameChangeDto(UserName.Trim(), CurrentPassword), PageToken);

        // The menu shows the name the page started with, so the page loads again with the new one.
        Navigation.NavigateTo("settings/security?changed=username", forceLoad: true);
    }, "userName", "currentPassword");
}
