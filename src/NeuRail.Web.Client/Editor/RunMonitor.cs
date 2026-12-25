using System.Globalization;
using System.Text.Json;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The editor's view of the latest run (R1.29, R1.53), built from its <see cref="RunEvent"/> stream: each step's
/// status, inputs, outputs, time and cache hit, the Console's entries, the Issues and the published results. The Step
/// Inspector and the node cards render from it. It also shows a stored run from Executions (R1.41), event by event.
/// </summary>
/// <param name="labelOf">The label of a widget by id, for the Console's lines.</param>
/// <param name="descriptorOf">A widget's descriptor by id, for <i>Why did this run?</i> in its own words; <see langword="null"/> when unknown.</param>
public sealed class RunMonitor(Func<string, string> labelOf, Func<string, Core.Descriptors.WidgetDescriptor?>? descriptorOf = null)
{
    private readonly Dictionary<string, StepState> _steps = new(StringComparer.Ordinal);
    private readonly List<ConsoleEntry> _console = [];
    private readonly List<ValidationIssue> _issues = [];
    private readonly List<ValidationIssue> _refused = [];
    private readonly List<RunResult> _results = [];
    private readonly List<IterationState> _iterations = [];
    private readonly List<TimelineEntry> _timeline = [];
    private int _traces;
    private readonly Dictionary<string, string> _frameOwners = new(StringComparer.Ordinal);
    private IterationState? _current;
    private string? _lastStarted;
    private string? _pausedBefore;
    private IReadOnlyDictionary<string, string> _storedLabels = new Dictionary<string, string>();

    /// <summary>Raised after every change.</summary>
    public event Action? Changed;

    /// <summary>Whether a run is in progress.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>How the last run ended; <see langword="null"/> before the first run and while one runs.</summary>
    public RunStatus? Status { get; private set; }

    /// <summary>How long the last run took, in milliseconds.</summary>
    public long? ElapsedMilliseconds { get; private set; }

    /// <summary>The widget a "Run this step" run targets, or <see langword="null"/> for a whole run.</summary>
    public string? TargetWidgetId { get; private set; }

    /// <summary>The steps of the last run, by widget id.</summary>
    public IReadOnlyDictionary<string, StepState> Steps => _steps;

    /// <summary>The Console: every event of the last run as a line, in order.</summary>
    public IReadOnlyList<ConsoleEntry> Console => _console;

    /// <summary>The Issues: the checks' issues, failures and the recommendations after each step.</summary>
    public IReadOnlyList<ValidationIssue> Issues => _issues;

    /// <summary>The issues that ended the last run before or as it started and that name a widget (R4.13): its card shows them.</summary>
    public IReadOnlyList<ValidationIssue> Refused => _refused;

    /// <summary>
    /// Takes the refused run's issues off the cards: a Check made since says what holds now. The Issues tab keeps the run's list.
    /// </summary>
    public void ClearRefused() => _refused.Clear();

    /// <summary>An issue as one terminal line (R4.14): its code, what happened and what to do.</summary>
    /// <param name="issue">The issue.</param>
    /// <returns>Such as <c>FCH5001: The credential "x" doesn't exist. Pick another.</c></returns>
    public static string IssueLine(ValidationIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        return $"{issue.Code}: {issue.Message}{Advice(issue.Recommendation)}";
    }

    /// <summary>The terminal level of an issue's severity: an error is logged as an error (R4.14).</summary>
    /// <param name="severity">The severity.</param>
    /// <returns>The level.</returns>
    public static RunLevel LevelOf(IssueSeverity severity) => severity switch
    {
        IssueSeverity.Error => RunLevel.Error,
        IssueSeverity.Warning => RunLevel.Warning,
        _ => RunLevel.Info,
    };

    private static string Advice(string? recommendation) => string.IsNullOrWhiteSpace(recommendation) ? string.Empty : " " + recommendation.Trim();

    /// <summary>The results published by output widgets, in order.</summary>
    public IReadOnlyList<RunResult> Results => _results;

    /// <summary>The items a For Each ran in the last run, in order, each with its steps (R2.17).</summary>
    public IReadOnlyList<IterationState> Iterations => _iterations;

    /// <summary>Each finished or failed step in run order, with its time, for the terminal's timeline (R3.5).</summary>
    public IReadOnlyList<TimelineEntry> Timeline => _timeline;

    /// <summary>The run's slowest step that ran (not from the cache), once two or more have; marked ⏱ (DEC-091).</summary>
    public TimelineEntry? Slowest => SlowestOf(_timeline);

    /// <summary>The run's step that used the most tokens, once two or more steps finished; marked ¤ (DEC-091).</summary>
    public TimelineEntry? Costliest => CostliestOf(_timeline);

    /// <summary>The tokens the run's steps used, or <see langword="null"/> when none reported any (DEC-091).</summary>
    public long? TotalTokens => _timeline.Any(entry => entry.Metrics.Usage?.TotalTokens is not null)
        ? _timeline.Sum(entry => entry.Metrics.Usage?.TotalTokens ?? 0)
        : null;

    /// <summary>The slowest step of <paramref name="entries"/> that ran, when two or more did.</summary>
    /// <param name="entries">A run's timeline.</param>
    /// <returns>The entry, or <see langword="null"/>.</returns>
    public static TimelineEntry? SlowestOf(IReadOnlyList<TimelineEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var ran = entries.Where(entry => !entry.FromCache && entry.ElapsedMilliseconds is not null).ToList();
        return ran.Count < 2 ? null : ran.MaxBy(entry => entry.ElapsedMilliseconds);
    }

    /// <summary>The step of <paramref name="entries"/> that used the most tokens, when two or more steps finished.</summary>
    /// <param name="entries">A run's timeline.</param>
    /// <returns>The entry, or <see langword="null"/> when none used tokens.</returns>
    public static TimelineEntry? CostliestOf(IReadOnlyList<TimelineEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Count < 2 ? null : entries.Where(entry => entry.Metrics.Usage?.TotalTokens > 0).MaxBy(entry => entry.Metrics.Usage!.TotalTokens);
    }

    /// <summary>Whether the run reached <see cref="TraceEntry.MaxPerRun"/> trace entries, so later ones weren't kept (R3.4).</summary>
    public bool TraceCapped => _traces > TraceEntry.MaxPerRun;

    /// <summary>
    /// The run's id, for the run control endpoints: from the start of its stream (<see cref="Accepted"/>) or from
    /// <see cref="RunStarted"/>; <see langword="null"/> before either.
    /// </summary>
    public string? RunId { get; private set; }

    /// <summary>
    /// What the run waits for before it starts (R8.17), one of <see cref="Api.RunWaits"/>; <see langword="null"/> for a
    /// run that has started, and when nothing runs.
    /// </summary>
    public string? Waits { get; private set; }

    /// <summary>The mode of the run shown (R3.20): final until its start event says otherwise.</summary>
    public RunMode Mode { get; private set; }

    /// <summary>Where the run waits at a breakpoint now (DEC-081), or <see langword="null"/> while it runs or after it ended.</summary>
    public RunPaused? Paused { get; private set; }

    /// <summary>
    /// What a widget asks before it acts (R7.7), or <see langword="null"/>. It isn't a pause: only its own answer ends it.
    /// </summary>
    public ApprovalRequested? Approval { get; private set; }

    /// <summary>The stored run shown, from Executions; <see langword="null"/> for a run started here.</summary>
    public Api.RunSummaryDto? Stored { get; private set; }

    /// <summary>The answer a Chat widget published for the Chat tab in this run, with the widget's id (R2.6).</summary>
    public (string WidgetId, Answer Answer)? LastAnswer { get; private set; }

    /// <summary>Starts a new run: clears the last one's state.</summary>
    /// <param name="targetWidgetId">The widget of a "Run this step" run, or <see langword="null"/>.</param>
    public void Start(string? targetWidgetId)
    {
        Reset();
        IsRunning = true;
        TargetWidgetId = targetWidgetId;
        Log(null, RunLevel.Info, targetWidgetId is null ? "Run requested." : $"Run this step requested for {LabelOf(targetWidgetId)}.");
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes what a run's stream says before its first event: the run's id, so it can be stopped while it waits, and
    /// what it waits for when it is over a cap (R8.17).
    /// </summary>
    /// <param name="runId">The run's id.</param>
    /// <param name="waits">What it waits for, one of <see cref="Api.RunWaits"/>; <see langword="null"/> when it started at once.</param>
    public void Accepted(string runId, string? waits)
    {
        ArgumentException.ThrowIfNullOrEmpty(runId);
        if (!IsRunning || RunId is not null)
        {
            return;
        }

        RunId = runId;
        Waits = waits;
        if (waits is not null)
        {
            Log(null, RunLevel.Info, $"Waiting for a place. {Api.RunWaits.Text(waits)}");
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// Shows a stored run (R1.41): its events are applied in order, and a run stored without its last event (cancelled,
    /// or the connection closed) ends as cancelled. Widgets since removed from the canvas keep the labels the run saw.
    /// </summary>
    /// <param name="run">The stored run.</param>
    public void Show(Api.RunDetailDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        Reset();
        Stored = run.Run;
        _storedLabels = run.Labels;
        TargetWidgetId = run.Run.TargetWidgetId;
        IsRunning = true;
        Log(null, RunLevel.Info, $"Stored run from {When(run.Run.StartedAt)}.");
        foreach (var runEvent in run.Events)
        {
            Apply(runEvent);
        }

        if (run.Run.Stage is Api.RunStage.Queued or Api.RunStage.Running)
        {
            // A run that hasn't ended has no record to replay yet, and nothing here stopped it (audit, Iteration 8).
            IsRunning = false;
            Log(null, RunLevel.Info, run.Run.Stage == Api.RunStage.Queued
                ? "This run hasn't started yet: it waits for a place. Open it again when it has ended."
                : "This run hasn't ended yet. Open it again when it has; its starter sees it live on the project's page.");
        }
        else
        {
            Stop(null);
        }

        Changed?.Invoke();
    }

    /// <summary>Clears the run shown, so the panel is ready for a new one.</summary>
    public void Clear()
    {
        Reset();
        Changed?.Invoke();
    }

    /// <summary>A widget's label: as on the canvas, else as the stored run saw it, else its id.</summary>
    /// <param name="widgetId">The widget.</param>
    /// <returns>The label.</returns>
    public string LabelOf(string widgetId) =>
        labelOf(widgetId) is var label && label == widgetId && _storedLabels.TryGetValue(widgetId, out var stored) ? stored : label;

    /// <summary>A run's start time as the Step Inspector and Executions show it, in the browser's time zone.</summary>
    /// <param name="utc">The time (UTC).</param>
    /// <returns>Such as <c>13 Dec 2026, 14:02</c>.</returns>
    public static string When(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The terminal's first line (R3.20, spec §6): it names a draft or a plan preview, with the draft's sample, so a draft's
    /// output is never mistaken for a final one.
    /// </summary>
    /// <param name="started">The run's start event.</param>
    /// <returns>The line.</returns>
    public static string StartedText(RunStarted started)
    {
        ArgumentNullException.ThrowIfNull(started);
        return started.Mode switch
        {
            RunMode.Draft when started.Sample is { } sample => string.Create(CultureInfo.InvariantCulture, $"Run started · DRAFT · {sample.Share} % {sample.Strategy}. Drafts save files with a .draft mark; use Render final for the real thing."),
            RunMode.Draft => "Run started · DRAFT. Drafts save files with a .draft mark; use Render final for the real thing.",
            RunMode.PlanPreview => "Run started · PLAN PREVIEW. Outputs show their plan and save nothing.",
            _ => "Run started.",
        };
    }

    private void Reset()
    {
        Mode = RunMode.Final;
        _steps.Clear();
        _console.Clear();
        _issues.Clear();
        _refused.Clear();
        _results.Clear();
        _iterations.Clear();
        _timeline.Clear();
        _traces = 0;
        _current = null;
        _frameOwners.Clear();
        _lastStarted = null;
        _pausedBefore = null;
        IsRunning = false;
        RunId = null;
        Waits = null;
        Paused = null;
        Approval = null;
        Status = null;
        ElapsedMilliseconds = null;
        TargetWidgetId = null;
        Stored = null;
        LastAnswer = null;
        _storedLabels = new Dictionary<string, string>();
    }

    /// <summary>Applies one event of the run.</summary>
    /// <param name="runEvent">The event.</param>
    public void Apply(RunEvent runEvent)
    {
        ArgumentNullException.ThrowIfNull(runEvent);
        switch (runEvent)
        {
            case RunStarted started:
                RunId = started.RunId;
                Waits = null;
                Mode = started.Mode;
                Log(null, RunLevel.Info, StartedText(started), LineKind.Run);
                break;
            case RunPaused paused:
                Pause(paused);
                break;
            case RunResumed resumed:
                Resume(resumed);
                break;
            case ApprovalRequested asked:
                Approval = asked;
                SetStatus(asked.WidgetId, StepStatus.Paused);
                Log(asked.WidgetId, RunLevel.Warning, $"{LabelOf(asked.WidgetId)} asks to use {asked.Name}, and waits for the answer.", LineKind.NeedsYou);
                break;
            case ApprovalAnswered answered:
                Approval = null;
                SetStatus(answered.WidgetId, StepStatus.Running);
                Log(answered.WidgetId, answered.Answer == ApprovalAnswer.Allowed ? RunLevel.Info : RunLevel.Warning, answered.Answer switch
                {
                    ApprovalAnswer.Allowed => $"Allowed: {LabelOf(answered.WidgetId)} may do it once.",
                    ApprovalAnswer.TimedOut => $"Nobody answered in time, which counts as no: {LabelOf(answered.WidgetId)} may not do it.",
                    _ => $"Refused: {LabelOf(answered.WidgetId)} may not do it.",
                }, LineKind.Resume);
                break;
            case ToolCallReported reported:
                LogCall(reported);
                break;
            case WidgetStarted started:
                _steps[started.WidgetId] = new StepState(started.WidgetId, StepStatus.Running);
                _lastStarted = started.WidgetId;
                Log(started.WidgetId, RunLevel.Info, $"{LabelOf(started.WidgetId)} started.", LineKind.Start);
                break;
            case WidgetSucceeded succeeded:
                _steps[succeeded.WidgetId] = new StepState(succeeded.WidgetId, StepStatus.Succeeded)
                {
                    Inputs = succeeded.Inputs,
                    Parameters = succeeded.Parameters,
                    Outputs = succeeded.Outputs,
                    Metrics = StepMetrics.From(succeeded),
                    ToolCalls = CallsOf(succeeded.WidgetId),
                };
                _timeline.Add(new TimelineEntry(succeeded.WidgetId, ItemOf(succeeded.WidgetId), StepStatus.Succeeded, StepMetrics.From(succeeded)) { IsTask = _current?.HelperId is not null });
                Log(succeeded.WidgetId, RunLevel.Info, (succeeded.FromCache
                    ? $"{LabelOf(succeeded.WidgetId)} reused its cached result."
                    : $"{LabelOf(succeeded.WidgetId)} finished in {succeeded.ElapsedMilliseconds} ms.") + TokensSuffix(succeeded.Usage), LineKind.Finish);
                LogWhy(succeeded.WidgetId, succeeded.Why, succeeded.FromCache);
                break;
            case WidgetFailed failed:
                _steps[failed.WidgetId] = new StepState(failed.WidgetId, StepStatus.Failed) { Message = failed.Message, Recommendation = failed.Recommendation, Metrics = StepMetrics.From(failed), ToolCalls = CallsOf(failed.WidgetId) };
                AddFailure(failed);
                _timeline.Add(new TimelineEntry(failed.WidgetId, ItemOf(failed.WidgetId), StepStatus.Failed, StepMetrics.From(failed)) { IsTask = _current?.HelperId is not null });
                Log(failed.WidgetId, RunLevel.Error, $"{LabelOf(failed.WidgetId)} failed ({failed.Code ?? IssueCodes.WidgetFailure}): {failed.Message}{Advice(failed.Recommendation)}" + TokensSuffix(failed.Usage), LineKind.Fail,
                    target: failed.Property is null ? null : new IssueTarget { WidgetId = failed.WidgetId, Property = failed.Property });
                LogWhy(failed.WidgetId, failed.Why, fromCache: false);
                break;
            case WidgetSkipped { Kind: SkipKind.NotTaken } skipped:
                _steps[skipped.WidgetId] = new StepState(skipped.WidgetId, StepStatus.NotTaken) { Message = skipped.Reason };
                Log(skipped.WidgetId, RunLevel.Info, $"{LabelOf(skipped.WidgetId)} was not taken: {skipped.Reason}", LineKind.Skip);
                break;
            case WidgetSkipped skipped:
                _steps[skipped.WidgetId] = new StepState(skipped.WidgetId, StepStatus.Skipped) { Message = skipped.Reason };
                Log(skipped.WidgetId, RunLevel.Warning, $"{LabelOf(skipped.WidgetId)} was skipped: {skipped.Reason}", LineKind.Skip);
                break;
            case IterationStarted iteration:
                _current = new IterationState(OwnerOf(iteration.FrameId), iteration.Index) { HelperId = iteration.WidgetId };
                _iterations.Add(_current);
                Log(_current.OwnerId, RunLevel.Info,
                    $"{LabelOf(_current.OwnerId)}: {_current.Place} {(iteration.WidgetId is { } helper ? $"goes to {LabelOf(helper)}" : "started")}.", LineKind.Item);
                break;
            case IterationCompleted iteration:
                var owner = OwnerOf(iteration.FrameId);
                var place = PlaceOf(iteration.Index);
                if (_current is { } item && item.OwnerId == owner && item.Index == iteration.Index)
                {
                    item.Status = iteration.Status;
                }

                _current = null;
                Log(owner, iteration.Status == RunStatus.Succeeded ? RunLevel.Info : RunLevel.Warning,
                    $"{LabelOf(owner)}: {place} {(iteration.Status == RunStatus.Succeeded ? "finished" : "failed")}.", LineKind.Item);
                break;
            case IssueRaised raised:
                _issues.Add(raised.Issue.Target is null ? raised.Issue.On(raised.WidgetId) : raised.Issue);
                Log(raised.WidgetId, LevelOf(raised.Issue.Severity), IssueLine(raised.Issue), LineKind.Issue, target: raised.Issue.Target);
                break;
            case ResultPublished { DataType: "answer" } published when AnswerOf(published.Value) is { } answer:
                LastAnswer = (published.WidgetId, answer);
                _results.Add(new RunResult(published.WidgetId, published.Title, answer.ToString()));
                Log(published.WidgetId, RunLevel.Info, $"{LabelOf(published.WidgetId)} answered.", LineKind.Result);
                break;
            case ResultPublished { DataType: "chart" } published when ChartOf(published.Value) is { } chart:
                _results.Add(new RunResult(published.WidgetId, published.Title, (string)BuiltInDataTypes.ChartToText.Convert(chart)) { Image = RunImage.Svg(chart.Svg) });
                Log(published.WidgetId, RunLevel.Info, $"{LabelOf(published.WidgetId)} drew a chart.", LineKind.Result);
                break;
            case ResultPublished published:
                _results.Add(new RunResult(published.WidgetId, published.Title, TextOf(published.Value)));
                Log(published.WidgetId, RunLevel.Info, $"{LabelOf(published.WidgetId)} published a result.", LineKind.Result);
                break;
            case TraceRaised trace:
                _traces++;
                _console.Add(new ConsoleEntry(
                    _console.Count + 1,
                    trace.WidgetId,
                    trace.Entry.Kind is TraceKind.Warning or TraceKind.NeedsYou ? RunLevel.Warning : RunLevel.Info,
                    $"{LabelOf(trace.WidgetId)} · {trace.Entry.Kind}: {trace.Entry.Message}")
                {
                    Details = trace.Entry.Details,
                    Kind = KindOf(trace.Entry.Kind),
                    Indent = IndentOf(trace.WidgetId) + 1,
                    Message = trace.Entry.Message,
                    DeveloperOnly = trace.Entry.Kind == TraceKind.Info,
                });
                break;
            case RunCompleted completed:
                Complete(completed);
                break;
        }

        // A step inside a For Each's item is kept per item too, so the Step Inspector can group them (R2.17).
        if (_current is { } current && StepIdOf(runEvent) is { } id && id != current.OwnerId && _steps.TryGetValue(id, out var step))
        {
            current.Steps[id] = step;
        }

        Changed?.Invoke();
    }

    /// <summary>Ends a run that stopped without its last event: cancelled, or the connection failed.</summary>
    /// <param name="message">What happened, or <see langword="null"/> when the user cancelled.</param>
    public void Stop(string? message)
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        Waits = null;
        Paused = null;
        Approval = null;
        Status = message is null ? RunStatus.Cancelled : RunStatus.Failed;
        foreach (var running in _steps.Values.Where(step => step.Status is StepStatus.Running or StepStatus.Paused).ToList())
        {
            _steps[running.WidgetId] = running with { Status = StepStatus.Cancelled };
        }

        Log(null, message is null ? RunLevel.Warning : RunLevel.Error, message ?? "Run cancelled.", message is null ? LineKind.Run : LineKind.Fail);
        Changed?.Invoke();
    }

    /// <summary>The state of a widget's step in the last run, or <see langword="null"/> when it didn't run.</summary>
    /// <param name="widgetId">The widget id.</param>
    /// <returns>The step.</returns>
    public StepState? StepOf(string widgetId) => _steps.GetValueOrDefault(widgetId);

    /// <summary>What to call a part of the frame that runs now: an item, or a task a lead gave a helper (DEC-145).</summary>
    /// <param name="index">Its position, from 0.</param>
    /// <returns>Such as <c>item 3</c> or <c>task 2</c>.</returns>
    public string PlaceOf(int index) => IterationState.PlaceText(index, _current?.HelperId is not null);

    /// <summary>
    /// What a lead and each of its helpers did in the last run (R7.10): the tasks, the calls their models made and the
    /// tokens. For a lead the tokens are everybody's, as its budget counts them.
    /// </summary>
    /// <param name="widgetId">The lead or a helper.</param>
    /// <returns>Such as <c>2 tasks · 3 calls · 4,310 tokens</c>; <see langword="null"/> for any other widget.</returns>
    public string? TallyOf(string widgetId)
    {
        var tasks = _iterations.Where(item => item.HelperId is not null && (item.HelperId == widgetId || item.OwnerId == widgetId)).ToList();
        if (tasks.Count == 0)
        {
            return null;
        }

        var isLead = tasks[0].OwnerId == widgetId;
        var steps = tasks.Select(item => item.Steps.GetValueOrDefault(item.HelperId!)).OfType<StepState>().ToList();
        var calls = isLead ? 0 : steps.Sum(step => step.ToolCalls);
        var tokens = steps.Sum(step => step.Metrics.Usage?.TotalTokens ?? 0) + (isLead ? StepOf(widgetId)?.Metrics.Usage?.TotalTokens ?? 0 : 0);
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return string.Create(culture, $"{tasks.Count} {(tasks.Count == 1 ? "task" : "tasks")}")
            + (calls == 0 ? string.Empty : string.Create(culture, $" · {calls} {(calls == 1 ? "call" : "calls")}"))
            + (tokens == 0 ? string.Empty : string.Create(culture, $" · {tokens:N0} tokens"));
    }

    private void SetStatus(string widgetId, StepStatus status) =>
        _steps[widgetId] = (_steps.GetValueOrDefault(widgetId) ?? new StepState(widgetId, status)) with { Status = status };

    private int CallsOf(string widgetId) => _steps.GetValueOrDefault(widgetId)?.ToolCalls ?? 0;

    /// <summary>The most characters of a call's inputs or result on its line; the Developer view has the rest.</summary>
    private const int MaxCallText = 160;

    // A call a model made (R7.8): one line when it starts, with its inputs, and one when it ends, with the result and the time.
    private void LogCall(ToolCallReported reported)
    {
        var call = reported.Call;
        if (call.State == ToolCallState.Started && _steps.TryGetValue(reported.WidgetId, out var step))
        {
            _steps[reported.WidgetId] = step with { ToolCalls = step.ToolCalls + 1 };
        }

        var inputs = string.Join(", ", call.Inputs.Select(input => $"{input.Key}: {input.Value}"));
        var took = call.ElapsedMilliseconds is { } elapsed ? $" in {elapsed} ms" : string.Empty;
        var result = string.IsNullOrWhiteSpace(call.Result) ? string.Empty : ": " + OneLine(call.Result);
        var text = call.State switch
        {
            ToolCallState.Started => $"{call.Tool}({OneLine(inputs)})",
            ToolCallState.Succeeded => $"{call.Tool} answered{took}{result}",
            ToolCallState.Refused => $"{call.Tool} was not called{result}",
            _ => $"{call.Tool} failed{took}{result}",
        };
        var details = call.State == ToolCallState.Started
            ? call.Inputs
            : call.Result is { Length: > 0 } whole ? new Dictionary<string, string> { ["result"] = whole } : null;
        _console.Add(new ConsoleEntry(
            _console.Count + 1,
            reported.WidgetId,
            call.State is ToolCallState.Started or ToolCallState.Succeeded ? RunLevel.Info : RunLevel.Warning,
            $"{LabelOf(reported.WidgetId)} · {text}")
        {
            Details = details is { Count: > 0 } ? details : null,
            Kind = call.State == ToolCallState.Started ? LineKind.Call : LineKind.CallResult,
            Indent = IndentOf(reported.WidgetId) + 1,
        });
    }

    private static string OneLine(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxCallText ? line : line[..MaxCallText] + "…";
    }

    // A pause before a widget marks a step that hasn't started; one at a checkpoint marks the running step.
    private void Pause(RunPaused paused)
    {
        Paused = paused;
        _pausedBefore = paused.Breakpoint == WidgetBase.BreakpointBefore && !_steps.ContainsKey(paused.WidgetId) ? paused.WidgetId : null;
        _steps[paused.WidgetId] = (_steps.GetValueOrDefault(paused.WidgetId) ?? new StepState(paused.WidgetId, StepStatus.Paused)) with { Status = StepStatus.Paused };
        var where = paused.Breakpoint == WidgetBase.BreakpointBefore ? $"before {LabelOf(paused.WidgetId)}" : $"at {LabelOf(paused.WidgetId)}'s checkpoint \"{paused.Breakpoint}\"";
        var item = paused.Item is { } index ? $" ({PlaceOf(index)})" : string.Empty;
        Log(paused.WidgetId, RunLevel.Warning, $"Paused {where}{item}.", LineKind.Pause);
    }

    private void Resume(RunResumed resumed)
    {
        Paused = null;
        if (_steps.TryGetValue(resumed.WidgetId, out var step) && step.Status == StepStatus.Paused)
        {
            if (_pausedBefore == resumed.WidgetId)
            {
                _steps.Remove(resumed.WidgetId);
            }
            else
            {
                _steps[resumed.WidgetId] = step with { Status = StepStatus.Running };
            }
        }

        _pausedBefore = null;
        var how = resumed.How switch
        {
            ResumeKind.StepOver => "Stepping over",
            ResumeKind.StepInto => "Stepping into",
            ResumeKind.Continue => "Continuing from",
            ResumeKind.Stop => "Stopped at",
            _ => "Nobody answered in time at",
        };
        Log(resumed.WidgetId, resumed.How is ResumeKind.Stop or ResumeKind.TimedOut ? RunLevel.Warning : RunLevel.Info, $"{how} {LabelOf(resumed.WidgetId)}.", LineKind.Resume);
    }

    // A failure shows under its own code (R4.15); one from a run stored before codes existed reads as a plain widget
    // failure. A refusal the engine also raised as an issue shows once (R4.13).
    private void AddFailure(WidgetFailed failed)
    {
        var code = failed.Code ?? IssueCodes.WidgetFailure;
        if (!_issues.Exists(item => item.Target?.WidgetId == failed.WidgetId && item.Code == code && item.Message == failed.Message))
        {
            _issues.Add(ValidationIssue.Error(code, failed.Message, failed.Recommendation).On(failed.WidgetId, failed.Property));
        }
    }

    private void Complete(RunCompleted completed)
    {
        IsRunning = false;
        Waits = null;
        Paused = null;
        Approval = null;
        Status = completed.Status;
        ElapsedMilliseconds = completed.ElapsedMilliseconds;

        // A run that was stopped on the server (R8.11) ends here, with a step still going: it was cancelled with the run.
        foreach (var running in _steps.Values.Where(step => step.Status is StepStatus.Running or StepStatus.Paused).ToList())
        {
            _steps[running.WidgetId] = running with { Status = StepStatus.Cancelled };
        }

        // The issues of a run the server refused say what they are about (R7.12), so each shows on its card, port or field,
        // and its terminal line opens it; one line per problem, with its advice (R4.14).
        _issues.InsertRange(0, completed.Issues);
        _refused.AddRange(completed.Issues.Where(issue => issue.Target?.WidgetId is not null));
        foreach (var issue in completed.Issues)
        {
            Log(issue.Target?.WidgetId, LevelOf(issue.Severity), IssueLine(issue), LineKind.Issue, target: issue.Target);
        }

        Log(null, completed.Status == RunStatus.Succeeded ? RunLevel.Info : RunLevel.Error, completed.Status switch
        {
            RunStatus.Succeeded => $"Run finished in {completed.ElapsedMilliseconds} ms." + TotalSuffix(),
            RunStatus.Cancelled => "Run cancelled.",
            _ => "Run failed.",
        }, completed.Status == RunStatus.Succeeded ? LineKind.Run : LineKind.Fail);
    }

    private static string? StepIdOf(RunEvent runEvent) => runEvent switch
    {
        WidgetStarted e => e.WidgetId,
        WidgetSucceeded e => e.WidgetId,
        WidgetFailed e => e.WidgetId,
        WidgetSkipped e => e.WidgetId,
        _ => null,
    };

    /// <summary>Adds a line the editor writes, such as <i>Continued with your edits</i> (DEC-091), under a widget.</summary>
    /// <param name="widgetId">The widget the line is about.</param>
    /// <param name="text">The line.</param>
    public void Note(string widgetId, string text)
    {
        Log(widgetId, RunLevel.Info, text);
        Changed?.Invoke();
    }

    // " · 412 tokens" after a step's line, when its model calls reported any (DEC-091).
    private static string TokensSuffix(ModelUsage? usage) =>
        usage?.TotalTokens is { } total ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" · {total:N0} tokens") : string.Empty;

    private string TotalSuffix() => TotalTokens is { } total
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" {total:N0} tokens in all.")
        : string.Empty;

    // Why did this run? (DEC-091) as a Developer line under the step's own.
    private void LogWhy(string widgetId, StepWhy? why, bool fromCache)
    {
        if (why is null)
        {
            return;
        }

        _console.Add(new ConsoleEntry(_console.Count + 1, widgetId, RunLevel.Info, StepWhyText.Describe(why, fromCache, descriptorOf?.Invoke(widgetId)))
        {
            Kind = LineKind.Info,
            Indent = IndentOf(widgetId) + 1,
            DeveloperOnly = true,
        });
    }

    private void Log(string? widgetId, RunLevel level, string text, LineKind kind = LineKind.Run, IssueTarget? target = null) =>
        _console.Add(new ConsoleEntry(_console.Count + 1, widgetId, level, text) { Kind = kind, Indent = IndentOf(widgetId), Target = target });

    // The widget whose frame an item belongs to. Run events name the frame, and a stored run's frame may be gone from the
    // canvas; but a frame's owner is always the last widget that started before the frame's first item.
    private string OwnerOf(string frameId)
    {
        if (!_frameOwners.TryGetValue(frameId, out var owner))
        {
            owner = _lastStarted ?? frameId;
            _frameOwners[frameId] = owner;
        }

        return owner;
    }

    // The terminal's indent: the run at 0, a widget at 1, a widget inside a For Each's item one deeper (R3.3).
    private int IndentOf(string? widgetId) => widgetId is null ? 0 : _current is { } item && item.OwnerId != widgetId ? 2 : 1;

    // The For Each item a step belongs to, or null for a step outside one (and for the For Each itself).
    private int? ItemOf(string widgetId) => _current is { } item && item.OwnerId != widgetId ? item.Index : null;

    private static LineKind KindOf(TraceKind kind) => kind switch
    {
        TraceKind.Step => LineKind.Step,
        TraceKind.Input => LineKind.Input,
        TraceKind.Output => LineKind.Output,
        TraceKind.Decision => LineKind.Decision,
        TraceKind.Query => LineKind.Query,
        TraceKind.Warning => LineKind.Warning,
        TraceKind.NeedsYou => LineKind.NeedsYou,
        _ => LineKind.Info,
    };

    // Results arrive as JSON; text is shown as it is, anything else as its JSON.
    private static Answer? AnswerOf(object? value)
    {
        try
        {
            return value switch
            {
                Answer answer => answer,
                JsonElement { ValueKind: JsonValueKind.Object } element => element.Deserialize<Answer>(JsonSerializerOptions.Web),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Chart? ChartOf(object? value)
    {
        try
        {
            return value switch
            {
                Chart chart => chart,
                JsonElement { ValueKind: JsonValueKind.Object } element => element.Deserialize<Chart>(JsonSerializerOptions.Web),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string TextOf(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString() ?? string.Empty,
        JsonElement element => element.GetRawText(),
        _ => value.ToString() ?? string.Empty,
    };
}

/// <summary>A step's status in the editor.</summary>
public enum StepStatus
{
    /// <summary>The widget is running.</summary>
    Running,

    /// <summary>The widget finished, or reused its cached result.</summary>
    Succeeded,

    /// <summary>The widget failed.</summary>
    Failed,

    /// <summary>The widget didn't run because a widget it needs failed.</summary>
    Skipped,

    /// <summary>The widget didn't run because the run went down another branch (R2.16).</summary>
    NotTaken,

    /// <summary>The run was cancelled while the widget ran.</summary>
    Cancelled,

    /// <summary>The run waits at a breakpoint before or inside the widget (DEC-081), or for an answer to it (R7.7).</summary>
    Paused,
}

/// <summary>How a Console line reads.</summary>
public enum RunLevel
{
    /// <summary>Progress.</summary>
    Info,

    /// <summary>Something to look at.</summary>
    Warning,

    /// <summary>A failure.</summary>
    Error,
}

/// <summary>One step of the last run.</summary>
/// <param name="WidgetId">The widget id.</param>
/// <param name="Status">Its status.</param>
public sealed record StepState(string WidgetId, StepStatus Status)
{
    /// <summary>The values it received.</summary>
    public IReadOnlyList<InputPreview> Inputs { get; init; } = [];

    /// <summary>The values bound to its query's parameters (C4), such as <c>@p1</c>.</summary>
    public IReadOnlyList<ParameterPreview> Parameters { get; init; } = [];

    /// <summary>The values it sent.</summary>
    public IReadOnlyList<OutputPreview> Outputs { get; init; } = [];

    /// <summary>Its time and whether it came from the cache, shared with its <see cref="TimelineEntry"/>.</summary>
    public StepMetrics Metrics { get; init; } = StepMetrics.None;

    /// <summary>How long it ran.</summary>
    public long? ElapsedMilliseconds => Metrics.ElapsedMilliseconds;

    /// <summary>Whether its result came from the step cache.</summary>
    public bool FromCache => Metrics.FromCache;

    /// <summary>How many calls its model asked for (R7.5), whether they ran or not.</summary>
    public int ToolCalls { get; init; }

    /// <summary>Why it failed or was skipped.</summary>
    public string? Message { get; init; }

    /// <summary>What to do about a failure.</summary>
    public string? Recommendation { get; init; }
}

/// <summary>One item a For Each ran (R2.17), or one task a lead gave a helper (R7.10).</summary>
/// <param name="ownerId">The id of the widget that owns the frame, such as a For Each.</param>
/// <param name="index">The item's position, from 0.</param>
public sealed class IterationState(string ownerId, int index)
{
    /// <summary>The id of the widget that owns the frame, such as a For Each.</summary>
    public string OwnerId { get; } = ownerId;

    /// <summary>The item's position, from 0.</summary>
    public int Index { get; } = index;

    /// <summary>The helper the task went to; <see langword="null"/> for an item, which every widget in the frame runs for.</summary>
    public string? HelperId { get; init; }

    /// <summary>What to call it: <c>item 3</c>, or <c>task 2</c> for a helper's.</summary>
    public string Place => PlaceText(Index, HelperId is not null);

    /// <summary>Names a part of a frame.</summary>
    /// <param name="index">Its position, from 0.</param>
    /// <param name="isTask">Whether it is a task of a helper.</param>
    /// <returns>The words.</returns>
    public static string PlaceText(int index, bool isTask) => $"{(isTask ? "task" : "item")} {index + 1}";

    /// <summary>How the item ended; <see langword="null"/> while it runs.</summary>
    public RunStatus? Status { get; set; }

    /// <summary>The steps of the frame's widgets for this item, by widget id.</summary>
    public Dictionary<string, StepState> Steps { get; } = new(StringComparer.Ordinal);
}

/// <summary>A Console line.</summary>
/// <param name="Number">Its position in the run, from 1.</param>
/// <param name="WidgetId">The widget it is about, or <see langword="null"/> for the run.</param>
/// <param name="Level">How it reads.</param>
/// <param name="Text">The line.</param>
public sealed record ConsoleEntry(int Number, string? WidgetId, RunLevel Level, string Text)
{
    /// <summary>What the line tells, for the Live Terminal's icon and colour (R3.3).</summary>
    public LineKind Kind { get; init; } = LineKind.Run;

    /// <summary>How deep the Live Terminal indents the line: 0 for the run, 1 for a widget, more inside a widget or a For Each item.</summary>
    public int Indent { get; init; }

    /// <summary>A trace entry's own words, without the widget's label; <see langword="null"/> for other lines.</summary>
    public string? Message { get; init; }

    /// <summary>Whether only the Developer view shows the line, such as the context pack sent to a model.</summary>
    public bool DeveloperOnly { get; init; }

    /// <summary>A trace entry's details (DEC-070), such as the context pack or the query; <see langword="null"/> for other lines.</summary>
    public IReadOnlyDictionary<string, string>? Details { get; init; }

    /// <summary>What an issue's line is about, so a click opens it (R7.12); <see langword="null"/> for other lines.</summary>
    public IssueTarget? Target { get; init; }

    /// <summary>What one click can do about it (R7.16), on an open problem's line.</summary>
    public IssueFix? Fix { get; init; }
}

/// <summary>What a Console line tells: a run event or a trace entry's <see cref="TraceKind"/> (R3.3).</summary>
public enum LineKind
{
    /// <summary>The run started, finished or was cancelled.</summary>
    Run,

    /// <summary>A widget started.</summary>
    Start,

    /// <summary>A widget finished.</summary>
    Finish,

    /// <summary>A widget or the run failed.</summary>
    Fail,

    /// <summary>A widget was skipped or not taken.</summary>
    Skip,

    /// <summary>A For Each item started or ended.</summary>
    Item,

    /// <summary>The run paused at a breakpoint.</summary>
    Pause,

    /// <summary>The run resumed.</summary>
    Resume,

    /// <summary>An issue was raised.</summary>
    Issue,

    /// <summary>A result was published.</summary>
    Result,

    /// <summary>A trace step.</summary>
    Step,

    /// <summary>A trace input.</summary>
    Input,

    /// <summary>A trace output.</summary>
    Output,

    /// <summary>A trace decision.</summary>
    Decision,

    /// <summary>A trace query.</summary>
    Query,

    /// <summary>A trace warning.</summary>
    Warning,

    /// <summary>The widget waits for the user.</summary>
    NeedsYou,

    /// <summary>A widget's model called a tool (R7.8).</summary>
    Call,

    /// <summary>How a tool call ended.</summary>
    CallResult,

    /// <summary>Anything else a trace tells.</summary>
    Info,
}

/// <summary>One step on the terminal's timeline (R3.5).</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="Item">The For Each item it ran in, from 0, or <see langword="null"/>.</param>
/// <param name="Status">How it ended: succeeded or failed.</param>
/// <param name="Metrics">Its time and whether it came from the cache; a failed step's time isn't reported.</param>
public sealed record TimelineEntry(string WidgetId, int? Item, StepStatus Status, StepMetrics Metrics)
{
    /// <summary>Whether <see cref="Item"/> is a task a lead gave this helper (R7.10).</summary>
    public bool IsTask { get; init; }

    /// <summary>How long it ran; <see langword="null"/> for a failed step.</summary>
    public long? ElapsedMilliseconds => Metrics.ElapsedMilliseconds;

    /// <summary>Whether its result came from the step cache.</summary>
    public bool FromCache => Metrics.FromCache;
}

/// <summary>
/// What a finished step measured, kept once for the step, its timeline entry and its card: the one place a new figure
/// (tokens, why it ran) is added.
/// </summary>
/// <param name="ElapsedMilliseconds">How long it ran, without pauses; <see langword="null"/> when not reported.</param>
/// <param name="FromCache">Whether its result came from the step cache.</param>
/// <param name="Usage">The model tokens it used (DEC-091), or <see langword="null"/>.</param>
/// <param name="Why">Why it ran or was reused (DEC-091), or <see langword="null"/> in older stored runs.</param>
public sealed record StepMetrics(long? ElapsedMilliseconds, bool FromCache, ModelUsage? Usage = null, StepWhy? Why = null)
{
    /// <summary>Nothing measured: a step still running, or one that failed.</summary>
    public static StepMetrics None { get; } = new(null, false);

    /// <summary>The figures a succeeded step reported.</summary>
    /// <param name="succeeded">The step's event.</param>
    /// <returns>Its metrics.</returns>
    public static StepMetrics From(WidgetSucceeded succeeded)
    {
        ArgumentNullException.ThrowIfNull(succeeded);
        return new(succeeded.ElapsedMilliseconds, succeeded.FromCache, succeeded.Usage, succeeded.Why);
    }

    /// <summary>The figures a failed step reported: no time, but the tokens it used and why it ran.</summary>
    /// <param name="failed">The step's event.</param>
    /// <returns>Its metrics.</returns>
    public static StepMetrics From(WidgetFailed failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return new(null, false, failed.Usage, failed.Why);
    }
}

/// <summary>A result an output widget published.</summary>
/// <param name="WidgetId">The widget.</param>
/// <param name="Title">The result's title, if it has one.</param>
/// <param name="Text">The result as text.</param>
public sealed record RunResult(string WidgetId, string? Title, string Text)
{
    /// <summary>A picture of the result, such as a chart's drawing, shown as an image; <see langword="null"/> for results without one.</summary>
    public RunImage? Image { get; init; }
}

/// <summary>A picture a result shows, always through an <c>&lt;img&gt;</c>, so it can't run script.</summary>
/// <param name="MediaType">The image's media type, such as <c>image/svg+xml</c>.</param>
/// <param name="Data">The image's bytes.</param>
public sealed record RunImage(string MediaType, byte[] Data)
{
    /// <summary>The image as a <c>data:</c> URI for an <c>&lt;img&gt;</c>.</summary>
    public string DataUri => $"data:{MediaType};base64,{Convert.ToBase64String(Data)}";

    /// <summary>An SVG drawing.</summary>
    /// <param name="svg">The SVG text.</param>
    /// <returns>The image.</returns>
    public static RunImage Svg(string svg) => new("image/svg+xml", System.Text.Encoding.UTF8.GetBytes(svg));
}
