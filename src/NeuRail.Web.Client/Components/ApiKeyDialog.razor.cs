using NeuRail.Core.References;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Creates an API key or edits one (R1.39, owner decision Q19). A new key gets a name, an optional description and a
/// value; an existing key keeps its name, and its description can change and its value be replaced by typing a new one.
/// The stored value is never shown: the server never sends it. A key can be bound to hosts and limited in uses a minute
/// and a month (R1.51). The dialog saves through the API itself, so a problem
/// such as a name in use shows on its field and the dialog stays open. Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class ApiKeyDialog : ApiPageBase
{
    /// <summary>The longest description, as the server allows.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest value, as the server allows.</summary>
    public const int MaxValueLength = 4000;

    /// <summary>The key to edit, or <see langword="null"/> to create one.</summary>
    [Parameter]
    public ApiKeyDto? Existing { get; set; }

    /// <summary>The text of the button that saves, such as "Create" or "Save".</summary>
    [Parameter]
    public string SaveText { get; set; } = "Save";

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private string Name { get; set; } = string.Empty;

    private string Description { get; set; } = string.Empty;

    private string Value { get; set; } = string.Empty;

    private bool Revealed { get; set; }

    private string Hosts { get; set; } = string.Empty;

    private int? RequestsPerMinute { get; set; }

    private int? RequestsPerMonth { get; set; }

    private string MonthHelp => Existing is { UsesThisMonth: > 0 } key ? $"Used {key.UsesThisMonth} times this month" : "Empty: no limit";

    private bool MultiLine { get; set; }

    private string ValueLabel => Existing is null ? "Value" : "New value (optional)";

    private string ValueHelp => Existing is null
        ? "Encrypted on the server and never shown again."
        : $"Leave it empty to keep the value set {ListPage.Updated(Existing.ValueSetAt)}. The value is never shown.";

    private string NameHelp => $"Used as {ReferenceSyntax.ApiKey.Reference(ReferenceNames.IsValid(Name.Trim()) ? Name.Trim() : "Name")}. {ReferenceNames.Rule}";

    // The rule shows once something is typed; the server's problem (such as a name in use) until the next save.
    private string? NameError => Name.Length > 0 && !ReferenceNames.IsValid(Name.Trim()) ? ReferenceNames.Rule : ProblemText("name");

    private string? ValueError => Value.Length > 0 && string.IsNullOrWhiteSpace(Value) ? "Type the key's value, not only spaces." : ProblemText("value");

    // A new key needs a value; an edit may keep the stored one (an empty field).
    private bool CanSave => !Busy
        && (Existing is not null || ReferenceNames.IsValid(Name.Trim()))
        && (Value.Length == 0 ? Existing is not null : !string.IsNullOrWhiteSpace(Value));

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="title">The dialog title, such as "New API key".</param>
    /// <param name="saveText">The text of the button that saves.</param>
    /// <param name="existing">The key to edit, or <see langword="null"/> to create one.</param>
    /// <returns>The saved key, without its value, or <see langword="null"/> when the user cancelled.</returns>
    public static async Task<ApiKeyDto?> ShowAsync(IDialogService dialogs, string title, string saveText, ApiKeyDto? existing = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<ApiKeyDialog>
        {
            { dialog => dialog.Existing, existing },
            { dialog => dialog.SaveText, saveText },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<ApiKeyDialog>(title, parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: ApiKeyDto saved } ? saved : null;
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Description = Existing?.Description ?? string.Empty;
        Hosts = Existing?.Hosts ?? string.Empty;
        RequestsPerMinute = Existing?.RequestsPerMinute;
        RequestsPerMonth = Existing?.RequestsPerMonth;
    }

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private void Cancel() => Dialog.Cancel();

    private void ToggleReveal() => Revealed = !Revealed;

    private void SetMultiLine(bool multiLine) => MultiLine = multiLine;

    private Task SaveAsync() => RunFormAsync(
        async () =>
        {
            var description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
            var hosts = string.IsNullOrWhiteSpace(Hosts) ? null : Hosts.Trim();
            var saved = Existing is null
                ? await Api.CreateApiKeyAsync(new ApiKeyCreateDto(Name.Trim(), description, Value, hosts, RequestsPerMinute, RequestsPerMonth), PageToken)
                : await Api.UpdateApiKeyAsync(
                    Existing.Id, new ApiKeyUpdateDto(description, Value.Length == 0 ? null : Value, hosts, RequestsPerMinute, RequestsPerMonth), PageToken);
            Value = string.Empty;
            Dialog.Close(DialogResult.Ok(saved));
        },
        "name",
        "description",
        "value",
        "hosts",
        "requestsPerMinute",
        "requestsPerMonth");
}
