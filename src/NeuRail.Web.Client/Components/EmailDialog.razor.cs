using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// The Profile page's email dialog (R1.44): confirms the current email, or moves to a new one after the current
/// password, with a 6-digit code sent to that address. On a server without email it moves to the new address without
/// a code, unconfirmed. Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class EmailDialog
{
    /// <summary>The account as the page shows it.</summary>
    [Parameter]
    [EditorRequired]
    public AccountDto Account { get; set; } = default!;

    /// <summary>Whether to confirm the current email; otherwise the dialog changes it.</summary>
    [Parameter]
    public bool Confirming { get; set; }

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private string NewEmail { get; set; } = string.Empty;

    private string CurrentPassword { get; set; } = string.Empty;

    private string Code { get; set; } = string.Empty;

    private bool CodeSent { get; set; }

    private string Address => Confirming ? Account.Email ?? string.Empty : NewEmail.Trim();

    private bool CanSendNew => NewEmail.Trim().Length > 0 && CurrentPassword.Length > 0;

    /// <summary>Opens the dialog and waits for it to close.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="account">The account.</param>
    /// <param name="confirming">Whether to confirm the current email rather than change it.</param>
    /// <returns>The account after the change, or <see langword="null"/> when the dialog was cancelled.</returns>
    public static async Task<AccountDto?> ShowAsync(IDialogService dialogs, AccountDto account, bool confirming)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<EmailDialog> { { dialog => dialog.Account, account }, { dialog => dialog.Confirming, confirming } };

        // A stray click outside mustn't lose a code the user is typing.
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true, BackdropClick = false };
        var reference = await dialogs.ShowAsync<EmailDialog>(confirming ? "Confirm email" : "Change email", parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: AccountDto changed } ? changed : null;
    }

    /// <inheritdoc />
    /// <remarks>The dialog has nothing to load: the page passes the account.</remarks>
    protected override Task OnParametersSetAsync() => Task.CompletedTask;

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private Task SendCodeAsync() => RunFormAsync(async () =>
    {
        await Api.SendEmailCodeAsync(new EmailCodeRequestDto(Address, Confirming ? null : CurrentPassword), PageToken);
        CodeSent = true;
    }, Confirming ? [] : ["email", "currentPassword"]);

    private Task ConfirmAsync() => RunFormAsync(async () => Dialog.Close(DialogResult.Ok(await Api.ChangeEmailAsync(new EmailChangeDto(Address, Code), PageToken))), "code");

    private Task SaveWithoutCodeAsync() =>
        RunFormAsync(async () => Dialog.Close(DialogResult.Ok(await Api.SetEmailAsync(new EmailSetDto(NewEmail.Trim(), CurrentPassword), PageToken))), "email", "currentPassword");

    private void UseAnotherAddress()
    {
        (CodeSent, Code, Error) = (false, string.Empty, null);
        ClearProblems();
    }

    private void Cancel() => Dialog.Cancel();
}
