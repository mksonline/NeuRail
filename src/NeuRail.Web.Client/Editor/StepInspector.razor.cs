using System.Globalization;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The run panel as the Step Inspector (R1.29, R1.53, DEC-050), docked on the right of the canvas: Run and Cancel, the
/// published results with a copy button, and three tabs. <b>Console</b> lists the run's events, filtered by widget or
/// level and searchable; <b>Step</b> shows the selected widget's inputs, outputs, time and cache hit, with Run this
/// step; <b>Issues</b> lists the checks' issues, failures and recommendations. Choosing a step selects its widget, and
/// selecting a widget shows its step. It shows only what the run events carry: names, never secret values.
/// </summary>
public sealed partial class StepInspector : IDisposable
{
    /// <summary>The Step tab's index.</summary>
    public const int StepTab = 1;

    /// <summary>The index of the Issues tab, where Check shows what it found.</summary>
    public const int IssuesTab = 2;

    /// <summary>The index of the Chat tab (R2.6).</summary>
    public const int ChatTab = 3;

    /// <summary>The index of the Decisions tab: what widgets guessed, to confirm or correct (R3.18).</summary>
    public const int DecisionsTab = 4;

    /// <summary>The index of the Artifacts tab: what widgets keep (R3.17).</summary>
    public const int ArtifactsTab = 5;

    /// <summary>The index of the Compare tab, shown while two runs are compared (R1.58); last, so the others keep theirs.</summary>
    public const int CompareTab = 6;

    private string? _widgetFilter;
    private RunLevel? _levelFilter;
    private string _search = string.Empty;
    private bool _developer;
    private string _chatMessage = string.Empty;
    private readonly HashSet<(int Entry, int Number)> _openCitations = [];

    /// <summary>Gets or sets the editor session.</summary>
    [CascadingParameter]
    public EditorSession Session { get; set; } = default!;

    /// <summary>Gets or sets whether runs reuse cached steps.</summary>
    [Parameter]
    public bool UseCache { get; set; } = true;

    /// <summary>Gets or sets the callback when Reuse cached steps changes.</summary>
    [Parameter]
    public EventCallback<bool> UseCacheChanged { get; set; }

    /// <summary>Gets or sets whether runs started here pause at breakpoints (DEC-081, owner decision Q4).</summary>
    [Parameter]
    public bool StopAtBreakpoints { get; set; } = true;

    /// <summary>Gets or sets the callback when Stop at breakpoints changes.</summary>
    [Parameter]
    public EventCallback<bool> StopAtBreakpointsChanged { get; set; }

    /// <summary>Raised to step, continue or stop the run that waits at a breakpoint.</summary>
    [Parameter]
    public EventCallback<RunCommand> OnControl { get; set; }

    /// <summary>Gets or sets the callback that starts a run: the widget id for Run this step, or <see langword="null"/>.</summary>
    [Parameter]
    public EventCallback<string?> OnRun { get; set; }

    /// <summary>Raised by Render final after a draft (R3.20): the page runs the workflow again in final mode.</summary>
    [Parameter]
    public EventCallback OnRenderFinal { get; set; }

    /// <summary>Gets or sets the callback that cancels the run.</summary>
    [Parameter]
    public EventCallback OnCancel { get; set; }

    /// <summary>Gets or sets the callback that closes the panel.</summary>
    [Parameter]
    public EventCallback OnClose { get; set; }

    /// <summary>Raised with a Chat tab message: the page runs the workflow to answer it (R2.6).</summary>
    [Parameter]
    public EventCallback<string> OnChat { get; set; }

    /// <summary>Raised with the answer chosen by "Use this": the page runs what is linked after the Conversation with it (R10.12).</summary>
    [Parameter]
    public EventCallback<ChatEntry> OnUseThis { get; set; }

    /// <summary>Gets or sets the open tab: 0 Console, 1 Step, 2 Issues, 3 Chat, 4 Compare.</summary>
    [Parameter]
    public int Tab { get; set; }

    /// <summary>Gets or sets the callback when the open tab changes.</summary>
    [Parameter]
    public EventCallback<int> TabChanged { get; set; }

    /// <summary>The workflow's stored runs, newest first, to compare the shown run with (R1.58).</summary>
    [Parameter]
    public IReadOnlyList<RunSummaryDto> History { get; set; } = [];

    /// <summary>Raised to compare the shown run with a stored one, or, with <see langword="null"/>, to stop comparing.</summary>
    [Parameter]
    public EventCallback<Guid?> OnCompare { get; set; }

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    [Inject]
    private ISnackbar Snackbar { get; set; } = default!;

    [Inject]
    private UserPreferencesState Preferences { get; set; } = default!;

    private RunMonitor Run => Session.Run;

    /// <inheritdoc />
    public void Dispose() => Session.Changed -= Refresh;

    /// <inheritdoc />
    protected override void OnInitialized() => Session.Changed += Refresh;

    // A widget selected on the canvas, or a run event, changes the session: show it here too.
    private void Refresh() => _ = InvokeAsync(StateHasChanged);

    private StepState? SelectedStep => Session.Selected is { } id ? Run.StepOf(id) : null;

    // A For Each shows every item it ran; a widget in its frame shows its step for each item (R2.17).
    private List<(int Index, RunStatus? Status, StepState? Step, string? HelperId)> SelectedItems => Session.Selected is { } id
        ? [.. Run.Iterations
            .Where(item => item.OwnerId == id || item.Steps.ContainsKey(id))
            .Select(item => (item.Index, item.OwnerId == id ? item.Status : null, item.OwnerId == id ? null : item.Steps[id], item.HelperId))]
        : [];

    private string? SelectedLabel => Session.Selected is { } id ? LabelOf(id) : null;

    private string StatusText => Run switch
    {
        { Paused: not null } => "Paused at a breakpoint.",
        { Approval: not null } => "Waiting for your answer.",
        { IsRunning: true, Waits: { } waits } => $"Waiting for a place. {RunWaits.Text(waits)}",
        { IsRunning: true } => "Running…",
        { Status: RunStatus.Succeeded } => $"Finished in {Seconds(Run.ElapsedMilliseconds)}.",
        { Status: RunStatus.Failed } => "The run failed. See Issues.",
        { Status: RunStatus.Cancelled } => "The run was cancelled.",
        _ => "Press Run to run the workflow as it is on the canvas, unsaved changes included.",
    };

    private IEnumerable<ConsoleEntry> FilteredConsole => Run.Console.Where(entry =>
        (_widgetFilter is null || entry.WidgetId == _widgetFilter)
        && (_levelFilter is null || entry.Level == _levelFilter)
        && (_search.Length == 0 || entry.Text.Contains(_search, StringComparison.OrdinalIgnoreCase)));

    private IEnumerable<(string Id, string Label)> Widgets => Session.Model.Nodes.Select(node => (node.Id, node.DisplayName));

    /// <summary>A step's status as people read it.</summary>
    /// <param name="status">The status.</param>
    /// <returns>Such as <c>Not taken</c>.</returns>
    public static string StatusName(StepStatus status) => status == StepStatus.NotTaken ? "Not taken" : status.ToString();

    private static Severity MessageSeverity(StepStatus status) => status switch
    {
        StepStatus.Failed => Severity.Error,
        StepStatus.NotTaken => Severity.Info,
        _ => Severity.Warning,
    };

    // A lead's list says who each task went to; a helper's own list doesn't need to.
    private string ItemName((int Index, RunStatus? Status, StepState? Step, string? HelperId) item) => item switch
    {
        { HelperId: null } => $"Item {item.Index + 1}",
        { Step: null } => $"Task {item.Index + 1} to {LabelOf(item.HelperId)}",
        _ => $"Task {item.Index + 1}",
    };

    private static string ItemClass((int Index, RunStatus? Status, StepState? Step, string? HelperId) item) =>
        item.Status == RunStatus.Failed || item.Step?.Status == StepStatus.Failed ? "item failed" : "item";

    private static string ItemText((int Index, RunStatus? Status, StepState? Step, string? HelperId) item) => item.Step switch
    {
        { } step => StatusName(step.Status) + (step.Message is { } message ? ": " + message : step.ElapsedMilliseconds is { } ms ? " in " + Seconds(ms) : string.Empty),
        null => item.Status?.ToString() ?? "Running",
    };

    /// <summary>Formats milliseconds for people: "120 ms" or "2.5 s".</summary>
    /// <param name="milliseconds">The duration.</param>
    /// <returns>The text.</returns>
    public static string Seconds(long? milliseconds) => milliseconds switch
    {
        null => "—",
        < 1000 => string.Create(CultureInfo.InvariantCulture, $"{milliseconds} ms"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{milliseconds / 1000.0:0.0#} s"),
    };

    private string LabelOf(string widgetId) => Session.Model.Find(widgetId)?.DisplayName ?? Run.LabelOf(widgetId);

    // Why did this run? (DEC-091), in the widget's own words; a step still running or skipped has no answer yet.
    private string WhyText(StepState step) => step.Status is StepStatus.Succeeded or StepStatus.Failed
        ? StepWhyText.Describe(step.Metrics.Why, step.FromCache, Session.Model.Find(step.WidgetId)?.Descriptor)
        : "—";

    private List<RunSummaryDto> CompareChoices => [.. History.Where(run => run.Id != Run.Stored?.Id)];

    private string IssuesTitle => $"Issues ({Run.Issues.Count + (Session.Check?.Issues.Count ?? 0)})";

    private string ArtifactsTitle => Session.ArtifactCounts.Count == 0 ? "Artifacts" : $"Artifacts ({Session.ArtifactCounts.Values.Sum()})";

    private IReadOnlyList<ComparedStep> Comparison => Session.Compare is { } other
        ? RunComparison.Of(Run, other, Session.Model.Nodes.Select(node => node.Id))
        : [];

    // Seconds too: runs a moment apart would otherwise read the same.
    private static string ChoiceText(RunSummaryDto run) =>
        string.Create(CultureInfo.CurrentCulture, $"{run.StartedAt.ToLocalTime():d MMM yyyy, HH:mm:ss} · {Pages.Executions.StatusText(run)}")
        + (run.TargetWidgetId is null ? string.Empty : " · one step");

    private static string CompareTitle(RunMonitor other) =>
        other.Stored is { } stored ? $"Compared with the stored run from {RunMonitor.When(stored.StartedAt)} ({stored.Status})." : "Compared with another run.";

    private static string SideText(StepState? step) => step is null ? "didn't run" : $"{step.Status} · {Seconds(step.ElapsedMilliseconds)}";

    private void ClearStored() => Run.Clear();

    private Task CompareAsync(Guid? runId) => OnCompare.InvokeAsync(runId);

    /// <summary>Check's issues, then the widgets with a newer version, as Issues lines.</summary>
    /// <param name="check">What Check found.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<ValidationIssue> CheckIssues(CheckResultDto check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return [
            .. check.Issues,
            .. check.Upgrades.Where(upgrade => !check.Issues.Any(item => item.Target?.WidgetId == upgrade.WidgetId && item.Code == IssueCodes.WidgetMigrated))
                .Select(upgrade => ValidationIssue.Info(
                IssueCodes.WidgetMigrated,
                $"This widget is version {upgrade.From}; this server has version {upgrade.To}.",
                "Runs upgrade it on the server; open the workflow again to see and save the new version.").On(upgrade.WidgetId)),
        ];
    }

    /// <summary>One line on what Check found.</summary>
    /// <param name="check">What Check found.</param>
    /// <returns>The line.</returns>
    public static string CheckSummary(CheckResultDto check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var errors = check.Issues.Count(item => item.Severity == IssueSeverity.Error);
        var warnings = check.Issues.Count(item => item.Severity == IssueSeverity.Warning);
        return (errors, warnings) switch
        {
            (0, 0) => "No problems found: the workflow is ready to run.",
            (0, _) => $"{Count(warnings, "warning")}. The workflow can run; read them first.",
            _ => $"{Count(errors, "error")} and {Count(warnings, "warning")}. Errors stop the run: fix them first.",
        };
    }

    /// <summary>The cost estimate in words: model calls, how many leave this network, and tokens when known.</summary>
    /// <param name="estimate">The estimate.</param>
    /// <returns>The text.</returns>
    public static string EstimateText(CostEstimateDto estimate)
    {
        ArgumentNullException.ThrowIfNull(estimate);
        if (estimate.ModelCalls == 0)
        {
            return "Cost: no step calls a model.";
        }

        var calls = $"Cost: {Count(estimate.ModelCalls, "model call")}, {estimate.ExternalCalls} to a provider that isn't local.";
        var text = (estimate.InputTokens, estimate.OutputTokens, estimate.FromRunAt) switch
        {
            ({ } input, { } output, { } at) => string.Create(CultureInfo.InvariantCulture, $"{calls} About {input:N0} tokens in and {output:N0} out, as in the run from {RunMonitor.When(at)}."),
            (null, { } output, _) => string.Create(CultureInfo.InvariantCulture, $"{calls} Up to {output:N0} tokens out, from the output limits. Run once for a fuller estimate."),
            _ => $"{calls} Run once for a token estimate.",
        };

        // R3.20: a draft runs repeat frames once, so Check gives its cost too when it differs.
        return estimate.Draft is not { } draft ? text : (draft.InputTokens, draft.OutputTokens) switch
        {
            ({ } input, { } output) => string.Create(CultureInfo.InvariantCulture, $"{text} A draft: {Count(draft.ModelCalls, "model call")}, about {input:N0} tokens in and {output:N0} out."),
            (null, { } output) => string.Create(CultureInfo.InvariantCulture, $"{text} A draft: {Count(draft.ModelCalls, "model call")}, up to {output:N0} tokens out."),
            _ => $"{text} A draft: {Count(draft.ModelCalls, "model call")}.",
        };
    }

    private static string Count(int count, string noun) => string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

    private string SourceOf(InputPreview input) =>
        $"{LabelOf(input.FromWidgetId)} · {input.FromPortId}" + (input.Name is { } name ? $" → {name}" : string.Empty);

    private Task RunAllAsync() => OnRun.InvokeAsync(null);

    // The Run button names a mode other than final (R3.20), so a draft is never started by mistake.
    private string RunLabel => Session.RunMode switch
    {
        RunMode.Draft => "Run draft",
        RunMode.PlanPreview => "Preview plan",
        _ => "Run",
    };

    private string ModeTitle => "What a draft changes: " + string.Join("; ", Session.DraftProfiles.Select(profile => $"{profile.Name}: {profile.Profile}")) + ".";

    private void ChooseMode(RunMode mode)
    {
        Session.ChosenMode = mode;
        StateHasChanged();
    }

    // Whether the canvas has a Conversation that takes its question from this tab.
    private bool HasChat => Session.Model.Nodes.Any(IsAsked);

    // Whether something is linked after such a Conversation: Use this has something to run (R10.12).
    private bool HasFollowers => Session.Model.Nodes.Any(node => IsAsked(node)
        && Session.Model.Links.Any(link => link.From.WidgetId == node.Id && link.From.PortId == "answer"));

    private bool IsAsked(EditorNode node) => node.Type == "flowchemy.chat"
        && !Session.Model.Links.Any(link => link.To.WidgetId == node.Id && link.To.PortId == "question");

    private async Task SendChatAsync()
    {
        var message = _chatMessage.Trim();
        if (message.Length == 0 || Run.IsRunning)
        {
            return;
        }

        _chatMessage = string.Empty;
        await OnChat.InvokeAsync(message.Length <= ChatRequestDto.MaxMessageLength ? message : message[..ChatRequestDto.MaxMessageLength]);
    }

    private async Task ChatKeyAsync(KeyboardEventArgs args)
    {
        if (args.Key == "Enter" && !args.ShiftKey)
        {
            await SendChatAsync();
        }
    }

    private void NewChat()
    {
        Session.Chat.Clear();
        _openCitations.Clear();
    }

    private void ToggleCitation(int entry, int number)
    {
        if (!_openCitations.Remove((entry, number)))
        {
            _openCitations.Add((entry, number));
        }
    }

    private Task RunStepAsync() => OnRun.InvokeAsync(Session.Selected);

    private async Task ShowStepAsync(string? widgetId)
    {
        if (widgetId is null)
        {
            return;
        }

        Session.Selected = widgetId;
        await TabChanged.InvokeAsync(StepTab);
    }

    private async Task ShowIssueAsync(IssueTarget target)
    {
        await ShowStepAsync(target.WidgetId);
        Session.Show(target);
    }

    private void SetWidgetFilter(string? widgetId) => _widgetFilter = string.IsNullOrEmpty(widgetId) ? null : widgetId;

    private void SetLevelFilter(RunLevel? level) => _levelFilter = level;

    private void SetSearch(string? text) => _search = text?.Trim() ?? string.Empty;

    private async Task CopyAsync(string text)
    {
        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", text);
            Snackbar.Add("Copied.", Severity.Success);
        }
        catch (JSException)
        {
            Snackbar.Add("The browser didn't allow copying. Select the text and copy it instead.", Severity.Warning);
        }
    }

    private static string IconOf(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => Icons.Material.Filled.Error,
        IssueSeverity.Warning => Icons.Material.Filled.Warning,
        _ => Icons.Material.Filled.Lightbulb,
    };

    private static Color ColorOf(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => Color.Error,
        IssueSeverity.Warning => Color.Warning,
        _ => Color.Info,
    };
}
