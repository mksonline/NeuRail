using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Components;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The Profile page (owner decision Q17, R1.44), from the settings menu: the full name, phone and date of birth, saved
/// together, and the email in its own card, confirmed or changed through <see cref="EmailDialog"/>.
/// </summary>
public sealed partial class Profile
{
    private static readonly DateTime EarliestBirthDate = new(1900, 1, 1);

    private MudButton? _changeButton;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    private AccountDto? Account { get; set; }

    private string FullName { get; set; } = string.Empty;

    private string PhoneNumber { get; set; } = string.Empty;

    private DateTime? DateOfBirth { get; set; }

    private bool Saved { get; set; }

    private string? EmailChanged { get; set; }

    // The latest date the picker offers; the server checks the date again.
    private static DateTime Today => DateTime.Today;

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        Account = await Api.GetAccountAsync(PageToken);
        (FullName, PhoneNumber, DateOfBirth) = (Account.FullName ?? string.Empty, Account.PhoneNumber ?? string.Empty, Account.DateOfBirth?.ToDateTime(TimeOnly.MinValue));
    }

    private Task SaveAsync()
    {
        Saved = false;
        return RunFormAsync(async () =>
        {
            Account = await Api.SaveProfileAsync(
                new ProfileInputDto(FullName, PhoneNumber, DateOfBirth is { } date ? DateOnly.FromDateTime(date) : null), PageToken);
            Saved = true;
        }, "fullName", "phoneNumber", "dateOfBirth");
    }

    private Task ConfirmEmailAsync() => EmailAsync(confirming: true);

    private Task ChangeEmailAsync() => EmailAsync(confirming: false);

    private async Task EmailAsync(bool confirming)
    {
        if (await EmailDialog.ShowAsync(Dialogs, Account!, confirming) is { } changed)
        {
            EmailChanged = confirming ? "Email confirmed."
                : changed.EmailConfirmed ? $"Your email is now {changed.Email}. Use it to sign in."
                : $"Your email is now {changed.Email}. It stays unconfirmed until this server can send email.";
            Account = changed;
        }

        // The dialog doesn't give the focus back, so keyboard users continue from the email card.
        if (_changeButton is not null)
        {
            await _changeButton.FocusAsync();
        }
    }
}
