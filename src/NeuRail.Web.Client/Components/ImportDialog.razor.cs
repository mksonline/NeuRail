using System.Globalization;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// Import (R1.32): choose a <c>.flowchemy.json</c> file, and either get a new project or the issue report, one entry per
/// issue with its code, severity, line and column, path, message and recommendation. Errors block; warnings offer
/// Import anyway. Closes with the new project.
/// </summary>
public sealed partial class ImportDialog : ApiPageBase
{
    /// <summary>The largest file the dialog reads; the server checks its own limit too.</summary>
    public const long MaxFileBytes = 5 * 1024 * 1024;

    private string? _text;

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    [Inject]
    private IEditorApi Editor { get; set; } = default!;

    private string? FileName { get; set; }

    private IReadOnlyList<ValidationIssue>? Issues { get; set; }

    private bool HasErrors => Issues?.Any(issue => issue.Severity == IssueSeverity.Error) == true;

    private bool CanImportAnyway => Issues is { Count: > 0 } && !HasErrors;

    /// <summary>Shows the dialog.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <returns>The new project with what the import noted, or <see langword="null"/> when nothing was imported.</returns>
    public static async Task<ImportResultDto?> ShowAsync(IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true, CloseOnEscapeKey = true, CloseButton = true };
        var reference = await dialogs.ShowAsync<ImportDialog>("Import a project", options);
        var result = await reference.Result;
        return result is { Canceled: false, Data: ImportResultDto imported } ? imported : null;
    }

    /// <summary>One issue as the report's first line: code, severity, position and path.</summary>
    /// <param name="issue">The issue.</param>
    /// <returns>For example <c>FCH3001 · error · line 17, col 22 · workflows[0].widgets[1].type</c>.</returns>
    public static string Heading(ValidationIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var parts = new List<string> { issue.Code, issue.Severity.ToString().ToLowerInvariant() };
        if (issue.Line is { } line)
        {
            parts.Add(issue.Column is { } column
                ? string.Create(CultureInfo.InvariantCulture, $"line {line}, col {column}")
                : string.Create(CultureInfo.InvariantCulture, $"line {line}"));
        }

        if (!string.IsNullOrEmpty(issue.Path))
        {
            parts.Add(issue.Path);
        }

        return string.Join(" · ", parts);
    }

    /// <inheritdoc />
    protected override Task LoadAsync() => Task.CompletedTask;

    private async Task ChooseAsync(InputFileChangeEventArgs args)
    {
        var file = args.File;
        Issues = null;
        if (file.Size > MaxFileBytes)
        {
            Error = "The file is larger than 5 MB.";
            return;
        }

        await RunAsync(async () =>
        {
            await using var content = file.OpenReadStream(MaxFileBytes, PageToken);
            using var reader = new StreamReader(content);
            _text = await reader.ReadToEndAsync(PageToken);
            FileName = file.Name;
        });
    }

    private Task ImportAsync(bool anyway) => RunAsync(async () =>
    {
        if (_text is null)
        {
            return;
        }

        var result = await Editor.ImportProjectAsync(new ImportDto(_text, anyway), PageToken);
        if (result.Project is not null)
        {
            Dialog.Close(DialogResult.Ok(result));
            return;
        }

        Issues = result.Issues;
    });

    private void Close() => Dialog.Cancel();

    private static Severity SeverityOf(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => Severity.Error,
        IssueSeverity.Warning => Severity.Warning,
        _ => Severity.Info,
    };
}
