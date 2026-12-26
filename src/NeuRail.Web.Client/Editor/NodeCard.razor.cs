using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// A widget's card on the canvas (R1.27), rendered from its descriptor (golden rule 2): a header with the icon, the
/// label (double-click to rename), the problems badge and remove; the Inputs section with the input ports on the left,
/// named inputs and the basic properties; advanced properties under "Additional parameters" (Expert view) or as Auto
/// chips (Designer view, R1.50); and the Output section with the output ports on the right. The canvas module finds
/// the ports by their <c>data-port-in</c> and <c>data-port-out</c> attributes. The card renders again only when its
/// widget, the session or its selection changed, so a large workflow stays smooth.
/// </summary>
public sealed partial class NodeCard
{
    private ElementReference _labelInput;
    private bool _editingLabel;
    private string _labelDraft = string.Empty;
    private bool _focusLabel;
    private bool _showAdvanced;
    private bool _showPreview;
    private (int Node, int Session, bool Selected, int Local, string? Loop) _rendered = (-1, -1, false, 0, null);
    private int _local;

    /// <summary>The widget.</summary>
    [Parameter]
    [EditorRequired]
    public EditorNode Node { get; set; } = default!;

    /// <summary>Whether the widget is selected.</summary>
    [Parameter]
    public bool Selected { get; set; }

    /// <summary>
    /// The widget's loop state (R4.16): <c>in-loop</c> while it is on a loop of links, <c>loop-route</c> while it is on
    /// the route a refused link would close; <see langword="null"/> otherwise.
    /// </summary>
    [Parameter]
    public string? Loop { get; set; }

    [Inject]
    private MudBlazor.IDialogService Dialogs { get; set; } = default!;

    /// <summary>The editor's shared state.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    // A collapsed card keeps its name, ports, run status and problems (R9.16). It opens by itself only to ask something.
    private bool Folded => Node.Collapsed && Asked is null;

    private string CardClass => (Selected ? "card selected" : "card") + (Folded ? " folded" : string.Empty) + Step?.Status switch
    {
        StepStatus.Running => " run-running",
        StepStatus.Succeeded => " run-succeeded",
        StepStatus.Failed => " run-failed",
        StepStatus.Skipped or StepStatus.Cancelled => " run-skipped",
        StepStatus.NotTaken => " run-not-taken",
        StepStatus.Paused => " run-paused",
        _ => string.Empty,
    } + (Loop is null ? string.Empty : " " + Loop);

    // What this widget asks before it acts (R7.7), whatever its type.
    private NeuRail.Core.Runs.ApprovalRequested? Asked => Session.Run.Approval is { } asked && asked.WidgetId == Node.Id ? asked : null;

    private StepState? Step => Session.Run.StepOf(Node.Id);

    private string StepLabel => Step switch
    {
        { Status: StepStatus.Running } => "Running",
        { Status: StepStatus.Succeeded, FromCache: true } => "Done (cached)",
        { Status: StepStatus.Succeeded } => "Done",
        { Status: StepStatus.Failed } => "Failed: " + Step.Message,
        { Status: StepStatus.Skipped } => "Skipped: " + Step.Message,
        { Status: StepStatus.NotTaken } => "Not taken: " + Step.Message,
        { Status: StepStatus.Cancelled } => "Cancelled",
        { Status: StepStatus.Paused } when Asked is not null => "Waiting for your answer",
        { Status: StepStatus.Paused } => Session.Run.Paused is { Breakpoint: var name } && name != NeuRail.Core.Widgets.WidgetBase.BreakpointBefore
            ? $"Paused at \"{name}\""
            : "Paused before this widget",
        _ => string.Empty,
    };

    private string StepIcon => Step switch
    {
        { Status: StepStatus.Succeeded, FromCache: true } => MudBlazor.Icons.Material.Filled.Bolt,
        { Status: StepStatus.Succeeded } => MudBlazor.Icons.Material.Filled.CheckCircle,
        { Status: StepStatus.Failed } => MudBlazor.Icons.Material.Filled.Error,
        { Status: StepStatus.NotTaken } => MudBlazor.Icons.Material.Filled.AltRoute,
        { Status: StepStatus.Paused } => MudBlazor.Icons.Material.Filled.PauseCircle,
        _ => MudBlazor.Icons.Material.Filled.DoNotDisturbOn,
    };

    private MudBlazor.Color StepColor => Step?.Status switch
    {
        StepStatus.Succeeded => MudBlazor.Color.Success,
        StepStatus.Failed => MudBlazor.Color.Error,
        StepStatus.Paused => MudBlazor.Color.Warning,
        _ => MudBlazor.Color.Default,
    };

    private string Style => FormattableString.Invariant($"left: {Node.X}px; top: {Node.Y}px; --accent: {CategoryColors.Of(Node.Descriptor?.Category)};");


    // The card's issues (R4.13): the browser's checks, the server's Check and a refused run's, each problem once.
    private IReadOnlyList<ValidationIssue> Issues => Session.IssuesOf(Node);

    private IssueSeverity? Level => EditorIssues.Highest(Issues);

    // The fixes whose field the card doesn't show now, such as an advanced setting in the Designer view; a field shows its own.
    private List<IssueFix> HiddenFixes =>
        [.. Issues.Select(issue => issue.Fix).OfType<IssueFix>().Distinct()
            .Where(fix => !BasicProperties.Any(property => property.Id == fix.Property)
                && (Session.View == EditorView.Designer || !ShowsAdvanced || !AdvancedProperties.Any(property => property.Id == fix.Property)))];

    // One line per problem, with its advice and code, in Check's words.
    private string IssuesText => TextOf(Issues);

    private string IssuesIcon => IconOf(Level);

    private MudBlazor.Color IssuesColor => ColorOf(Level);

    // An issue about a port, such as a missing link or a type that doesn't fit, shows at the port too (R7.13).
    private List<ValidationIssue> PortIssues(string port) => [.. Issues.Where(issue => issue.Target?.Port == port)];

    private string InRowClass(string port) =>
        Session.Shown is { } shown && shown.WidgetId == Node.Id && shown.Port == port ? "port-row shown" : "port-row";

    // A click on an issue of an advanced setting opens its field.
    private bool ShowsAdvanced => _showAdvanced
        || (Session.Shown is { Property: { } property } shown && shown.WidgetId == Node.Id && AdvancedProperties.Any(each => each.Id == property));

    private static string TextOf(IEnumerable<ValidationIssue> issues) => string.Join(" ", issues.Select(EditorIssues.Text));

    private static string IconOf(IssueSeverity? level) => level switch
    {
        IssueSeverity.Error => MudBlazor.Icons.Material.Filled.Error,
        IssueSeverity.Warning => MudBlazor.Icons.Material.Filled.Warning,
        _ => MudBlazor.Icons.Material.Filled.Info,
    };

    private static MudBlazor.Color ColorOf(IssueSeverity? level) => level switch
    {
        IssueSeverity.Error => MudBlazor.Color.Error,
        IssueSeverity.Warning => MudBlazor.Color.Warning,
        _ => MudBlazor.Color.Info,
    };

    private string IssuesLabel => Level switch
    {
        IssueSeverity.Error => "Errors",
        IssueSeverity.Warning => "Warnings",
        _ => "Advice",
    };

    // Corrections (the overrides editor) are made in the Decisions tab, not on the card (R3.18).
    private IReadOnlyList<PropertyDescriptor> BasicProperties =>
        [.. Node.Descriptor?.Properties.Where(property => property.Group == PropertyGroup.Basic && property.Editor != Editors.Overrides) ?? []];

    private IReadOnlyList<PropertyDescriptor> AdvancedProperties =>
        [.. Node.Descriptor?.Properties.Where(property => property.Group == PropertyGroup.Advanced && property.Editor != Editors.Overrides) ?? []];

    /// <summary>The header badge: how many artifacts this widget keeps and how many of your corrections it has (R3.17).</summary>
    public (string Text, string Label)? ArtifactBadge
    {
        get
        {
            var kept = Session.ArtifactCounts.GetValueOrDefault(Node.Id);
            var corrections = NodeCorrections.Of(Node).Count;
            if (kept == 0 && corrections == 0)
            {
                return null;
            }

            var text = corrections == 0 ? $"▤ {kept}" : $"▤ {kept} ✎ {corrections}";
            var label = $"{kept} {(kept == 1 ? "artifact" : "artifacts")} kept" + (corrections == 0 ? string.Empty : $", {corrections} {(corrections == 1 ? "correction" : "corrections")} of yours") + ". Show them.";
            return (text, label);
        }
    }

    // The text a widget with placeholders gives, from the last Check: only the server knows the widget (R9.6).
    private string? Preview => Session.Check?.Previews.GetValueOrDefault(Node.Id);

    // A widget that says what table it reads can show what is known of it (R6.6), whatever its type.
    private bool ReadsATable => Node.Outputs.Any(port => port.DataType == BuiltInDataTypes.TableSource.Id);

    private Task ShowOntologyAsync() => SourceOntologyDialog.ShowAsync(Dialogs, Node.DisplayName, WidgetSources.Read(Node, Session));

    private Task ShowArtifactsAsync() => Session.ShowArtifacts?.Invoke(Node.Id, null) ?? Task.CompletedTask;

    /// <inheritdoc />
    protected override bool ShouldRender()
    {
        var now = (Node.Revision, Session.Revision, Selected, _local, Loop);
        if (now == _rendered)
        {
            return false;
        }

        _rendered = now;
        return true;
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_focusLabel)
        {
            _focusLabel = false;
            await _labelInput.FocusAsync();
        }
    }

    // An input with no link yet is drawn hollow.
    private string InPortClass(string port) => Session.Model.LinksInto(Node.Id, port).Count == 0 ? "port in open" : "port in";

    private static string PortColor(string dataType) => $"--port: {CategoryColors.OfDataType(dataType)};";

    private void Select() => Session.Selected = Node.Id;

    private void Remove() => Session.Model.RemoveNode(Node.Id);

    private void ToggleBreakpoint() => Session.Model.SetBreakpointBefore(Node.Id, !Node.BreaksBefore);

    // "Run to here" (DEC-091): the page that shows the session runs the workflow up to this widget.
    private Task RunToHereAsync() => Session.RunToHere?.Invoke(Node.Id) ?? Task.CompletedTask;

    private void ToggleFold() => Session.Model.SetCollapsed(Node.Id, !Folded);

    private void ToggleAdvanced()
    {
        _showAdvanced = !_showAdvanced;
        _local++;
    }

    private void TogglePreview()
    {
        _showPreview = !_showPreview;
        _local++;
    }

    private void EditLabel()
    {
        _labelDraft = Node.DisplayName;
        _editingLabel = true;
        _focusLabel = true;
        _local++;
    }

    private void LabelButtonKey(KeyboardEventArgs args)
    {
        if (args.Key is "Enter" or "F2")
        {
            EditLabel();
        }
    }

    private void LabelKey(KeyboardEventArgs args)
    {
        if (args.Key == "Enter")
        {
            CommitLabel();
        }
        else if (args.Key == "Escape")
        {
            StopEditingLabel();
        }
    }

    // Typing the widget's own name clears the label, so the card follows the widget's name.
    private void CommitLabel()
    {
        if (!_editingLabel)
        {
            return;
        }

        Session.Model.SetLabel(Node.Id, _labelDraft.Trim() == Node.Descriptor?.Name ? null : _labelDraft);
        StopEditingLabel();
    }

    private void StopEditingLabel()
    {
        _editingLabel = false;
        _local++;
    }
}
