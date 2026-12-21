using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The Artifacts tab (spec §9, DEC-093): what each widget keeps, by widget, by run or by source, with a preview per kind
/// (text, JSON, a table grid, an image), where each was used, its versions with a line diff, and Copy id, Pin and
/// Delete. Confidential artifacts are previewed masked by the server.
/// </summary>
public sealed partial class ArtifactsView : IDisposable
{
    /// <summary>The most table rows a preview shows.</summary>
    public const int MaxPreviewRows = 50;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private ArtifactListDto? _listing;
    private int _loadedRevision = -1;
    private string? _loadedWidget;
    private string? _loadedRun;
    private bool _loading;
    private string? _error;
    private ArtifactDetailDto? _detail;
    private ArtifactContentDto? _preview;
    private string? _previewText;
    private TablePreview? _table;
    private string? _diffAgainst;
    private IReadOnlyList<DiffLine>? _diff;
    private string? _diffProblem;

    /// <summary>The ways to group artifacts.</summary>
    public enum Lens
    {
        /// <summary>Widget ▸ folder ▸ artifact.</summary>
        Widget,

        /// <summary>A run ▸ widget ▸ how it used each artifact.</summary>
        Run,

        /// <summary>A file the widgets read ▸ everything made about it.</summary>
        Source,
    }

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    [Inject]
    private IEditorApi Editor { get; set; } = default!;

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    [Inject]
    private IDialogService Dialogs { get; set; } = default!;

    /// <summary>How artifacts are grouped.</summary>
    public Lens Current { get; private set; } = Lens.Widget;

    /// <summary>The run the By run lens shows.</summary>
    public string? RunId { get; private set; }

    /// <summary>The selected artifact.</summary>
    public ArtifactDto? Selected { get; private set; }

    private IReadOnlyList<ArtifactDto> Items => _listing?.Items ?? [];

    private IEnumerable<(string Id, string Label)> WidgetChoices => Session.Model.Nodes.Select(node => (node.Id, node.DisplayName));

    /// <summary>The artifacts grouped by widget, then folder.</summary>
    public IEnumerable<(string Widget, IEnumerable<(string Folder, IReadOnlyList<ArtifactDto> Items)> Folders)> ByWidget => Items
        .GroupBy(item => item.WidgetId)
        .Select(widget => (widget.Key, widget.GroupBy(item => item.Folder).Select(folder => (folder.Key, (IReadOnlyList<ArtifactDto>)[.. folder]))));

    /// <summary>The files the widgets read (sources), each with the artifacts made about the same subject.</summary>
    public IEnumerable<(ArtifactDto Source, IReadOnlyList<ArtifactDto> Made)> BySource => Items
        .Where(item => item.Folder == "sources")
        .GroupBy(item => item.Subject)
        .Select(group => group.First())
        .Select(source => (source, (IReadOnlyList<ArtifactDto>)[.. Items.Where(item => item.Id != source.Id && item.Folder != "sources" && Related(source.Subject, item.Subject))]));

    /// <inheritdoc />
    public void Dispose() => Session.Changed -= OnSessionChanged;

    /// <inheritdoc />
    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        if (NeedsLoad)
        {
            await LoadAsync();
        }
    }

    private bool NeedsLoad => _loadedRevision != Session.ArtifactsRevision || _loadedWidget != Session.ArtifactsWidget
        || (Current == Lens.Run ? RunId : null) != _loadedRun || (Session.ArtifactsSelect is not null && !_loading);

    private void OnSessionChanged()
    {
        if (NeedsLoad && !_loading)
        {
            _ = InvokeAsync(LoadAsync);
        }
    }

    private async Task LoadAsync()
    {
        _loading = true;
        _loadedRevision = Session.ArtifactsRevision;
        _loadedWidget = Session.ArtifactsWidget;
        _loadedRun = Current == Lens.Run ? RunId : null;
        var select = Session.ArtifactsSelect;
        Session.ArtifactsSelect = null;
        try
        {
            _listing = await Editor.GetArtifactsAsync(Session.ProjectId, WorkflowDocument.MainId, _loadedWidget, _loadedRun, CancellationToken.None);
            _error = null;
            var chosen = select is null ? null : Items.FirstOrDefault(item => item.Name == select) ?? Items.FirstOrDefault(item => Unhashed(item.Name) == Unhashed(select));
            if (chosen is not null)
            {
                await SelectAsync(chosen);
            }
            else if (Selected is not null && Items.All(item => item.Id != Selected.Id))
            {
                ClearSelection();
            }
        }
        catch (ApiException exception)
        {
            _error = exception.Message;
        }
        finally
        {
            _loading = false;
        }

        StateHasChanged();
    }

    private async Task SetLensAsync(Lens lens)
    {
        Current = lens;
        if (lens == Lens.Run && RunId is null)
        {
            RunId = _listing?.Runs.FirstOrDefault()?.RunId;
        }

        await LoadAsync();
    }

    private async Task SetRunAsync(string? runId)
    {
        RunId = runId;
        await LoadAsync();
    }

    private async Task SetWidgetAsync(string? widgetId)
    {
        Session.ArtifactsWidget = widgetId;
        await LoadAsync();
    }

    /// <summary>Selects an artifact: its detail and preview.</summary>
    /// <param name="item">The artifact.</param>
    /// <returns>A task that completes when both are loaded.</returns>
    public async Task SelectAsync(ArtifactDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Selected = item;
        _diff = null;
        _diffAgainst = null;
        _diffProblem = null;
        _detail = await Editor.GetArtifactAsync(Session.ProjectId, item.Id, CancellationToken.None);
        _preview = await Editor.GetArtifactContentAsync(Session.ProjectId, item.Id, CancellationToken.None);
        (_previewText, _table) = Format(item, _preview);
    }

    private void ClearSelection()
    {
        Selected = null;
        _detail = null;
        _preview = null;
        _previewText = null;
        _table = null;
        _diff = null;
    }

    private async Task CompareAsync(ArtifactDto other)
    {
        if (Selected is null || _previewText is null)
        {
            return;
        }

        var content = await Editor.GetArtifactContentAsync(Session.ProjectId, other.Id, CancellationToken.None);
        var (text, _) = Format(other, content);
        _diffAgainst = other.Name;
        _diff = text is null ? null : LineDiff.Compare(text, _previewText);
        _diffProblem = text is null ? content.Problem ?? "That version has no text to compare." : _diff is null ? "Too large to compare." : null;
    }

    private async Task CopyAsync(string text)
    {
        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", text);
            Snackbar.Add("Copied.", Severity.Success);
        }
        catch (JSException)
        {
            Snackbar.Add("The browser didn't allow copying. Select the id and copy it instead.", Severity.Warning);
        }
    }

    private async Task PinAsync(ArtifactDto item)
    {
        try
        {
            await Editor.PinArtifactAsync(Session.ProjectId, item.Id, !item.Pinned, CancellationToken.None);
            Snackbar.Add(item.Pinned ? "Unpinned: clean-up may remove it when no run needs it." : "Pinned: clean-up keeps it.", Severity.Success);
            await ReloadSelectedAsync(item.Id);
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Message, Severity.Warning);
        }
    }

    private async Task DeleteAsync(ArtifactDto item)
    {
        var answer = await Dialogs.ShowMessageBoxAsync(new MessageBoxOptions
        {
            Title = "Delete artifact",
            Message = $"Move {item.Name} to the trash? It is deleted after 7 days; a run that needs it makes it again.",
            YesText = "Delete",
            CancelText = "Keep",
        });
        if (answer != true)
        {
            return;
        }

        try
        {
            await Editor.DeleteArtifactAsync(Session.ProjectId, item.Id, CancellationToken.None);
            ClearSelection();
            await LoadAsync();
        }
        catch (ApiException exception)
        {
            Snackbar.Add(exception.Message, Severity.Warning);
        }
    }

    private async Task ReloadSelectedAsync(string id)
    {
        await LoadAsync();
        if (Items.FirstOrDefault(item => item.Id == id) is { } again)
        {
            await SelectAsync(again);
        }
    }

    // The text shown for a preview: JSON indented; a table artifact also as a grid.
    private static (string? Text, TablePreview? Table) Format(ArtifactDto item, ArtifactContentDto? content)
    {
        if (content?.Text is not { } text)
        {
            return (null, null);
        }

        if (content.MediaType != "application/json")
        {
            return (text, null);
        }

        try
        {
            var json = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 64 });
            return (json?.ToJsonString(Indented) ?? "null", item.Kind == "table" ? TablePreview.From(json) : null);
        }
        catch (JsonException)
        {
            return (text, null);
        }
    }

    // Whether an artifact is about a source: the same subject, or a part of it.
    private static bool Related(string source, string subject) =>
        subject == source || subject.StartsWith(source + ".", StringComparison.Ordinal);

    private static string Unhashed(string name) => name.LastIndexOf('@') is > 0 and var at ? name[..at] : name;

    private string LabelOf(string widgetId) => Session.Model.Find(widgetId)?.DisplayName ?? widgetId;

    private string StepLabel(string stepId) => stepId.IndexOf('#', StringComparison.Ordinal) is > 0 and var item
        ? $"{LabelOf(stepId[..item])} (item {stepId[(item + 1)..]})"
        : LabelOf(stepId);

    /// <summary>The status chip of a row: ♻ reused, ● new, ↧ read.</summary>
    /// <param name="item">The artifact.</param>
    /// <returns>The chip's text.</returns>
    public static string Chip(ArtifactDto item) => item?.LastRole switch
    {
        "reused" => "♻ reused",
        "produced" => "● new",
        "read" => "↧ read",
        _ => "kept",
    };

    /// <summary>A size for people.</summary>
    /// <param name="bytes">The size in bytes.</param>
    /// <returns>Such as <c>12.3 KB</c>.</returns>
    public static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };

    private static string When(DateTimeOffset at) => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.CurrentCulture);

    private static string Icon(string folder) => folder switch
    {
        "sources" => Icons.Material.Filled.Description,
        "inferences" => Icons.Material.Filled.Psychology,
        "renders" => Icons.Material.Filled.Image,
        "files" => Icons.Material.Filled.InsertDriveFile,
        _ => Icons.Material.Filled.Inventory2,
    };

    private string? ImageUri => Selected is { } item && _preview?.Bytes is { } bytes && item.MediaType is "image/svg+xml" or "image/png" or "image/jpeg"
        ? $"data:{item.MediaType};base64,{Convert.ToBase64String(bytes)}"
        : null;

    /// <summary>A table artifact's first rows as a grid.</summary>
    /// <param name="Columns">The column names.</param>
    /// <param name="Rows">The first rows, each cell as text.</param>
    /// <param name="Total">How many rows it has.</param>
    public sealed record TablePreview(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows, int Total)
    {
        /// <summary>Reads a table artifact (<c>{ columns: [{ name }], rows: [[…]] }</c>), or <see langword="null"/>.</summary>
        /// <param name="json">The artifact's JSON.</param>
        /// <returns>The preview.</returns>
        public static TablePreview? From(JsonNode? json)
        {
            if (json?["columns"] is not JsonArray columns || json["rows"] is not JsonArray rows)
            {
                return null;
            }

            var names = columns.Select(column => column?["name"]?.ToString() ?? string.Empty).ToList();
            var shown = rows.Take(MaxPreviewRows)
                .Select(row => (IReadOnlyList<string>)[.. (row as JsonArray ?? []).Select(cell => cell is JsonValue value && value.TryGetValue<string>(out var text) ? text : cell?.ToJsonString() ?? string.Empty)])
                .ToList();
            return new TablePreview(names, shown, rows.Count);
        }
    }
}
