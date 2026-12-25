using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace NeuRail.Web.Client.Components;

/// <summary>
/// A workflow's history (R8.5), opened from the project settings menu: its versions, newest first, what changed
/// between two of them or between one and the editor, and Restore. Open it with <see cref="ShowAsync"/>; it answers
/// with the version to restore, which the page then saves as a new version.
/// </summary>
public sealed partial class WorkflowHistoryDialog : ApiPageBase
{
    /// <summary>Stands for the editor's own content in the "to" list.</summary>
    private const int Editor = 0;

    private readonly Dictionary<int, WorkflowDocument> _documents = [];
    private int _from;
    private int _to = Editor;
    private IReadOnlyList<WorkflowChange>? _changes;

    /// <summary>The project.</summary>
    [Parameter]
    public Guid ProjectId { get; set; }

    /// <summary>The workflow as the editor has it now, unsaved changes included.</summary>
    [Parameter]
    public WorkflowDocument Current { get; set; } = default!;

    /// <summary>The widget catalog, for the names the changes use.</summary>
    [Parameter]
    public IReadOnlyCollection<WidgetDescriptor> Catalog { get; set; } = [];

    /// <summary>Whether the editor has changes that aren't saved.</summary>
    [Parameter]
    public bool Dirty { get; set; }

    [CascadingParameter]
    private IMudDialogInstance Dialog { get; set; } = default!;

    [Inject]
    private IEditorApi Workflows { get; set; } = default!;

    private WorkflowHistoryDto? History { get; set; }

    private string ChangesLabel => _to == Editor ? $"What changed from version {_from} to the editor now" : $"What changed from version {_from} to version {_to}";

    /// <summary>Opens a workflow's history.</summary>
    /// <param name="dialogs">The dialog service.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="current">The workflow as the editor has it.</param>
    /// <param name="catalog">The widget catalog.</param>
    /// <param name="dirty">Whether the editor has unsaved changes.</param>
    /// <returns>The number of the version to restore, or <see langword="null"/> when the dialog was only closed.</returns>
    public static async Task<int?> ShowAsync(IDialogService dialogs, Guid projectId, WorkflowDocument current, IReadOnlyCollection<WidgetDescriptor> catalog, bool dirty)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        var parameters = new DialogParameters<WorkflowHistoryDialog>
        {
            { dialog => dialog.ProjectId, projectId },
            { dialog => dialog.Current, current },
            { dialog => dialog.Catalog, catalog },
            { dialog => dialog.Dirty, dirty },
        };
        var options = new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true, CloseOnEscapeKey = true, CloseButton = true };
        var reference = await dialogs.ShowAsync<WorkflowHistoryDialog>("History", parameters, options);
        return await reference.Result is { Canceled: false, Data: int number } ? number : null;
    }

    /// <inheritdoc />
    protected override async Task LoadAsync()
    {
        History = await Workflows.GetWorkflowHistoryAsync(ProjectId, Current.Id, PageToken);
        if (History.Versions.Count > 0)
        {
            // What the editor changed since the latest save is the first thing to ask of a history.
            _from = History.Versions[0].Number;
            await CompareAsync();
        }
    }

    /// <inheritdoc />
    protected override string MessageFor(ApiException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Status == 404 ? "This project or version no longer exists. Close this and reload the page." : exception.Message;
    }

    private static string ClassOf(WorkflowChangeKind kind) => kind switch
    {
        WorkflowChangeKind.Added => "added",
        WorkflowChangeKind.Removed => "removed",
        _ => "changed",
    };

    private void Close() => Dialog.Cancel();

    private void Restore(int number) => Dialog.Close(DialogResult.Ok(number));

    private Task CompareFromAsync(int number) => SetFromAsync(number);

    private Task SetFromAsync(int number)
    {
        _from = number;
        return RunAsync(CompareAsync);
    }

    private Task SetToAsync(int number)
    {
        _to = number;
        return RunAsync(CompareAsync);
    }

    private async Task CompareAsync()
    {
        _changes = null;
        var from = await DocumentAsync(_from);
        var to = _to == Editor ? Current : await DocumentAsync(_to);
        _changes = WorkflowComparison.Of(from, to, Catalog);
    }

    private async Task<WorkflowDocument> DocumentAsync(int number)
    {
        if (!_documents.TryGetValue(number, out var document))
        {
            document = (await Workflows.GetWorkflowVersionAsync(ProjectId, Current.Id, number, PageToken)).Document;
            _documents[number] = document;
        }

        return document;
    }
}
