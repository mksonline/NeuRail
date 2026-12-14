using NeuRail.Core.References;
using NeuRail.Core.Variables;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Creates or edits a variable (R1.38, owner decision Q18): its name, whether it is static or runtime, and a static
/// variable's value with the type inferred from it. It saves through the API itself, so a problem such as a name in use
/// shows on its field and the dialog stays open. Open it with <see cref="ShowAsync"/>.
/// </summary>
public sealed partial class VariableDialog : ApiPageBase
{
    /// <summary>The longest static value, as the server allows.</summary>
    public const int MaxValueLength = 4000;

    /// <summary>The variable to edit, or <see langword="null"/> to create one.</summary>
    [Parameter]
    public VariableDto? Existing { get; set; }

    /// <summary>The text of the button that saves, such as "Create" or "Save".</summary>
    [Parameter]
    public string SaveText { get; set; } = "Save";

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    private string Name { get; set; } = string.Empty;

    private VariableKind Kind { get; set; }

    private string Value { get; set; } = string.Empty;

    private bool Renamed => Existing is not null && !string.Equals(Existing.Name, Name.Trim(), StringComparison.Ordinal) && ReferenceNames.IsValid(Name.Trim());

    private string NameHelp => $"Used in widget text as {ReferenceSyntax.Variable.Prefix}{(ReferenceNames.IsValid(Name.Trim()) ? Name.Trim() : "Name")}. {ReferenceNames.Rule}";

    // The rule shows once something is typed; the server's problem (such as a name in use) until the next save.
    private string? NameError => Name.Length > 0 && !ReferenceNames.IsValid(Name.Trim()) ? ReferenceNames.Rule : ProblemText("name");

    private string TypeHelp => $"Type: {VariableTypes.Label(VariableTypes.Infer(Value))}, inferred from the value.";

    private string? ValueError => ReferenceSyntax.FindAny(Value) is { } sign
        ? $"{sign.Prefix} always starts a reference, and a value can't refer to a variable or an API key."
        : ProblemText("value");

    private bool CanSave => !Busy && ReferenceNames.IsValid(Name.Trim()) && (Kind == VariableKind.Runtime || ReferenceSyntax.FindAny(Value) is null);

    /// <summary>Opens the dialog and waits for the user.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="title">The dialog title, such as "New variable".</param>
    /// <param name="saveText">The text of the button that saves.</param>
    /// <param name="existing">The variable to edit, or <see langword="null"/> to create one.</param>
    /// <returns>The saved variable, or <see langword="null"/> when the user cancelled.</returns>
    public static async Task<VariableDto?> ShowAsync(IDialogService dialogs, string title, string saveText, VariableDto? existing = null)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<VariableDialog>
        {
            { dialog => dialog.Existing, existing },
            { dialog => dialog.SaveText, saveText },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };
        var reference = await dialogs.ShowAsync<VariableDialog>(title, parameters, options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: VariableDto saved } ? saved : null;
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Name = Existing?.Name ?? string.Empty;
        Kind = Existing?.Kind ?? VariableKind.Static;
        Value = Existing?.Value ?? string.Empty;
    }

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private void Cancel() => Dialog.Cancel();

    private Task SaveAsync() => RunFormAsync(
        async () =>
        {
            var input = new VariableInputDto(Name.Trim(), Kind, Kind == VariableKind.Static ? Value : null);
            var saved = Existing is null
                ? await Api.CreateVariableAsync(input, PageToken)
                : await Api.UpdateVariableAsync(Existing.Id, input, PageToken);
            Dialog.Close(DialogResult.Ok(saved));
        },
        "name",
        "value");
}
