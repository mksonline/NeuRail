using NeuRail.Core.Artifacts;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The Decisions tab (spec §9, DEC-093): every inference of each widget's latest run, lowest confidence first, with
/// Confirm, Choose, Edit, Regenerate and Reject. An action is a property edit on the widget's corrections
/// (<see cref="NodeCorrections"/>), so it applies on the next run and Save keeps it; stale corrections can be re-attached
/// or dropped.
/// </summary>
public sealed partial class DecisionsView : IDisposable
{
    /// <summary>Below this confidence a guess counts as one NeuRail wasn't sure about.</summary>
    public const double Unsure = 0.7;

    private IReadOnlyList<Row> _rows = [];
    private int _loadedRevision = -1;
    private bool _loading;
    private string? _error;
    private string? _widgetFilter;
    private string? _kindFilter;
    private InferenceStatus? _statusFilter;
    private Row? _editing;
    private string _editValue = string.Empty;
    private Row? _regenerating;
    private string _hint = string.Empty;

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    [Inject]
    private IEditorApi Editor { get; set; } = default!;

    /// <summary>The inferences shown, after the filters.</summary>
    public IReadOnlyList<Row> Shown => [.. _rows.Where(row =>
        (_widgetFilter is null || row.WidgetId == _widgetFilter)
        && (_kindFilter is null || row.Inference.Kind == _kindFilter)
        && (_statusFilter is null || row.Inference.Status == _statusFilter))];

    /// <summary>The corrections whose question is gone from the widget's latest run: stale too.</summary>
    public IReadOnlyList<(EditorNode Node, Override Correction)> Orphans
    {
        get
        {
            var asked = _rows.Select(row => (row.WidgetId, row.Inference.Subject, row.Inference.Kind)).ToHashSet();
            var ran = _rows.Select(row => row.WidgetId).ToHashSet(StringComparer.Ordinal);
            return [.. Session.Model.Nodes
                .Where(node => ran.Contains(node.Id))
                .SelectMany(node => NodeCorrections.Of(node).Select(correction => (node, correction)))
                .Where(pair => !asked.Contains((pair.node.Id, pair.correction.Subject, pair.correction.Kind)))];
        }
    }

    private int UnsureCount => _rows.Count(row => row.Inference.Status == InferenceStatus.Inferred && (row.Inference.Confidence ?? 1) < Unsure);

    private IEnumerable<string> Kinds => _rows.Select(row => row.Inference.Kind).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private IEnumerable<(string Id, string Label)> WidgetChoices => _rows
        .Select(row => row.WidgetId)
        .Distinct(StringComparer.Ordinal)
        .Select(id => (id, LabelOf(id)));

    /// <inheritdoc />
    public void Dispose() => Session.Changed -= OnSessionChanged;

    /// <inheritdoc />
    protected override void OnInitialized() => Session.Changed += OnSessionChanged;

    /// <inheritdoc />
    protected override async Task OnParametersSetAsync()
    {
        if (_loadedRevision != Session.ArtifactsRevision)
        {
            await LoadAsync();
        }
    }

    /// <summary>The correction the editor holds now for a row, if any (it may not have run yet).</summary>
    /// <param name="row">The row.</param>
    /// <returns>The correction.</returns>
    public Override? CorrectionOf(Row row) =>
        Session.Model.Find(row.WidgetId) is { } node ? Overrides.Find(NodeCorrections.Of(node), row.Inference.Subject, row.Inference.Kind) : null;

    private void OnSessionChanged()
    {
        if (_loadedRevision != Session.ArtifactsRevision && !_loading)
        {
            _ = InvokeAsync(LoadAsync);
        }
    }

    private async Task LoadAsync()
    {
        _loading = true;
        _loadedRevision = Session.ArtifactsRevision;
        try
        {
            var found = await Editor.GetDecisionsAsync(Session.ProjectId, WorkflowDocument.MainId, CancellationToken.None);
            _rows = [.. found.Widgets
                .SelectMany(widget => widget.Decisions.Select(decision => new Row(widget.WidgetId, decision.ArtifactId, decision.Masked, decision.Inference)))
                .OrderBy(row => row.Inference.Status == InferenceStatus.Stale ? 0 : 1)
                .ThenBy(row => row.Inference.Confidence ?? 1)
                .ThenBy(row => row.Inference.Subject, StringComparer.Ordinal)];
            _error = null;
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

    private void Apply(Row row, OverrideAction action, string? value = null, string? hint = null)
    {
        if (Session.Model.Find(row.WidgetId) is not { } node)
        {
            return;
        }

        var correction = NodeCorrections.Make(row.Inference, action, value, hint);
        if (correction.Problem() is null)
        {
            NodeCorrections.Set(Session.Model, node, Overrides.With(NodeCorrections.Of(node), correction));
        }

        _editing = null;
        _regenerating = null;
    }

    private void Drop(string widgetId, string subject, string kind)
    {
        if (Session.Model.Find(widgetId) is { } node)
        {
            NodeCorrections.Set(Session.Model, node, Overrides.Without(NodeCorrections.Of(node), subject, kind));
        }
    }

    // A stale correction made to apply to the decision as it stands now: same action and value, the new anchor.
    private void Reattach(Row row)
    {
        if (Session.Model.Find(row.WidgetId) is { } node && CorrectionOf(row) is { } correction)
        {
            NodeCorrections.Set(Session.Model, node, Overrides.With(NodeCorrections.Of(node), correction with { BasedOn = row.Inference.Anchor }));
        }
    }

    private void StartEdit(Row row)
    {
        _editing = row;
        _regenerating = null;
        _editValue = row.Masked ? string.Empty : CorrectionOf(row)?.Value ?? row.Inference.Answer ?? string.Empty;
    }

    private void StartRegenerate(Row row)
    {
        _regenerating = row;
        _editing = null;
        _hint = CorrectionOf(row)?.Hint ?? string.Empty;
    }

    private void SetWidgetFilter(string? id) => _widgetFilter = id;

    private void SetKindFilter(string? kind) => _kindFilter = kind;

    private void SetStatusFilter(InferenceStatus? status) => _statusFilter = status;

    private string LabelOf(string widgetId) => Session.Model.Find(widgetId)?.DisplayName ?? widgetId;

    private static string Percent(double? confidence) => confidence is { } value ? $"{value * 100:0}%" : "–";

    private static string StatusText(InferenceStatus status) => status switch
    {
        InferenceStatus.Confirmed => "✓ confirmed",
        InferenceStatus.Overridden => "✎ corrected",
        InferenceStatus.Rejected => "✕ rejected",
        InferenceStatus.Stale => "⊘ stale",
        _ => "inferred",
    };

    /// <summary>What the editor's correction will do on the next run, in words, or <see langword="null"/> when it is what ran.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The words.</returns>
    public string? PendingText(Row row)
    {
        var correction = CorrectionOf(row);
        if (correction is null)
        {
            return row.Inference.Status is InferenceStatus.Inferred ? null : "Your correction was dropped: the next run uses what was found.";
        }

        var ran = row.Inference.Status is not (InferenceStatus.Inferred or InferenceStatus.Stale) && correction.BasedOn == row.Inference.Anchor
            && (correction.Action != OverrideAction.Choose && correction.Action != OverrideAction.Edit || correction.Value == row.Inference.Correction);
        if (ran)
        {
            return null;
        }

        if (correction.BasedOn != row.Inference.Anchor)
        {
            return "Your correction was made before the input changed, so it isn't applied. Re-attach it or drop it.";
        }

        var what = correction.Action switch
        {
            OverrideAction.Confirm => "confirmed",
            OverrideAction.Regenerate => correction.Hint is { Length: > 0 } hint ? $"asked again: \"{hint}\"" : "asked again",
            OverrideAction.Reject => "rejected: the run stops until the input changes",
            _ => row.Masked ? "your value" : $"\"{correction.Value}\"",
        };
        return $"Next run: {what}.";
    }

    /// <summary>One inference of a widget.</summary>
    /// <param name="WidgetId">The widget.</param>
    /// <param name="ArtifactId">The inferences artifact that keeps it.</param>
    /// <param name="Masked">Whether its values are masked (Confidential).</param>
    /// <param name="Inference">The inference.</param>
    public sealed record Row(string WidgetId, string ArtifactId, bool Masked, Inference Inference);
}
