using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Pages;

/// <summary>
/// The Settings page (R1.30), opened from the settings menu: the theme, whether the editor's widget panel floats or is
/// docked, the editor's Designer or Expert view, and Memory (R2.7, P12): Remember chats, and the remembered chats to
/// read and delete. Each choice is saved as soon as it is made (DEC-028).
/// </summary>
public sealed partial class Settings
{
    private readonly CancellationTokenSource _page = new();
    private List<ConversationSummaryDto>? _conversations;
    private ConversationDto? _shown;

    [Inject]
    private INeuRailApi Api { get; set; } = default!;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    [Inject]
    private NavigationManager Navigation { get; set; } = default!;

    private string? Error { get; set; }

    private PreferencesDto Current => Preferences.Current;

    /// <summary>Stops following preference changes and cancels the page's calls.</summary>
    public void Dispose()
    {
        Preferences.Changed -= OnChanged;
        _page.Cancel();
        _page.Dispose();
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        Preferences.Changed += OnChanged;
        await LoadConversationsAsync();
    }

    private async Task LoadConversationsAsync()
    {
        try
        {
            _conversations = [.. await Api.GetConversationsAsync(null, _page.Token)];
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            _conversations = [];
            Error = $"The remembered chats couldn't be loaded: {exception.Message}";
        }
    }

    private async Task ToggleAsync(ConversationSummaryDto conversation)
    {
        Error = null;
        if (_shown?.Id == conversation.Id)
        {
            _shown = null;
            return;
        }

        try
        {
            _shown = await Api.GetConversationAsync(conversation.Id, _page.Token);
        }
        catch (ApiException exception)
        {
            Error = exception.Status == 404 ? "That chat was deleted." : exception.Message;
            await LoadConversationsAsync();
        }
    }

    private async Task DeleteAsync(ConversationSummaryDto conversation)
    {
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete chat",
            Message = $"Delete the remembered chat \"{conversation.Title}\" from {conversation.ProjectName}? This can't be undone.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        if (answer != true)
        {
            return;
        }

        await RunAsync(() => Api.DeleteConversationAsync(conversation.Id, _page.Token));
    }

    private async Task DeleteAllAsync()
    {
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete all chats",
            Message = $"Delete all {_conversations?.Count} remembered chats? This can't be undone.",
            YesText = "Delete all",
            CancelText = "Keep",
        });
        if (answer != true)
        {
            return;
        }

        await RunAsync(() => Api.DeleteConversationsAsync(_page.Token));
    }

    // A delete, then the list again; a chat that's already gone counts as deleted.
    private async Task RunAsync(Func<Task> delete)
    {
        Error = null;
        try
        {
            await delete();
        }
        catch (ApiException exception) when (exception.Status != 404)
        {
            Error = exception.Message;
        }

        _shown = null;
        await LoadConversationsAsync();
    }

    private void OnChanged() => _ = InvokeAsync(StateHasChanged);

    private async Task SaveAsync(PreferencesChangeDto change)
    {
        Error = null;
        try
        {
            await Preferences.SaveAsync(change, CancellationToken.None);
        }
        catch (ApiException exception) when (exception.Status == ApiException.Unauthorized)
        {
            Navigation.NavigateToSignIn();
        }
        catch (ApiException exception)
        {
            Error = $"Your choice applies now, but it couldn't be saved: {exception.Message}";
        }
    }
}
