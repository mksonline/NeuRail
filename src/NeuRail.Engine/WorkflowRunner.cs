using System.Runtime.CompilerServices;
using System.Threading.Channels;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NeuRail.Engine;

/// <summary>
/// Runs workflows: checks them, orders their widgets and runs the widgets one at a time, streaming
/// <see cref="RunEvent"/>s (<c>docs/ARCHITECTURE.md</c> §6). It keeps the order and the events (AR-F23): which widget
/// runs next, which is skipped, where the run waits, and how it ends. Around each widget's sealed lifecycle
/// (<see cref="WidgetBase.RunAsync"/>) a <see cref="StepExecutor"/> resolves inputs, looks up the
/// <see cref="StepCache"/>, applies the time and output-size quotas, redacts previews and runs the step
/// recommendations (DEC-044); a <see cref="FrameRunner"/> runs frames. Register it scoped with
/// <see cref="EngineServiceCollectionExtensions.AddNeuRailEngine"/>, so widgets get the services of the scope that
/// runs the workflow.
/// </summary>
public sealed class WorkflowRunner
{
    private readonly IWidgetCatalog _catalog;
    private readonly IServiceProvider _services;
    private readonly EngineOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly HashSet<Type> _widgetServices;
    private readonly StepExecutor _steps;
    private readonly FrameRunner _frames;

    /// <summary>Creates a runner.</summary>
    /// <param name="catalog">The widget types workflows may use.</param>
    /// <param name="services">The host's services. Widgets get the ones registered as <see cref="WidgetServiceType"/> through <see cref="IWidgetContext.Services"/>, and no others (DEC-106).</param>
    /// <param name="options">The limits.</param>
    /// <param name="timeProvider">The clock for timeouts and timings.</param>
    /// <param name="loggerFactory">Creates the engine's and the widgets' loggers; nothing is logged when <see langword="null"/>.</param>
    /// <param name="stepCache">The step cache shared by the host's runs; a cache of this runner's own when <see langword="null"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A limit in <paramref name="options"/> is below 1.</exception>
    public WorkflowRunner(
        IWidgetCatalog catalog,
        IServiceProvider services,
        EngineOptions options,
        TimeProvider timeProvider,
        ILoggerFactory? loggerFactory = null,
        StepCache? stepCache = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxWidgetsPerRun, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.WidgetTimeoutSeconds, 1, nameof(options));
        options.CheckWidgetTimeouts();
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxPreviewLength, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxOutputCharacters, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.SlowStepSeconds, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxItemsPerFrame, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxWidgetRunsPerRun, 1, nameof(options));
        _catalog = catalog;
        _services = services;
        _options = options;
        _time = timeProvider;
        _widgetServices = services.GetService(typeof(IEnumerable<WidgetServiceType>)) is IEnumerable<WidgetServiceType> listed
            ? [.. listed.Select(service => service.Type)]
            : [];
        var loggers = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = loggers.CreateLogger<WorkflowRunner>();
        _steps = new StepExecutor(
            catalog,
            services,
            options,
            timeProvider,
            stepCache ?? new StepCache(timeProvider, options),
            loggers,
            _logger,
            new ArtifactUses(services.GetService(typeof(IArtifactWorkspace)) as IArtifactWorkspace, timeProvider, _logger));
        _frames = new FrameRunner(this, _steps, catalog.DataTypes, options, _logger);
        _steps.RunHelper = _frames.RunHelperAsync;
    }

    /// <summary>Runs every widget of a workflow, reusing cached steps; see <see cref="RunAsync(WorkflowDocument, string, RunOptions, CancellationToken)"/>.</summary>
    /// <param name="workflow">The workflow to run.</param>
    /// <param name="workspaceId">The workspace that owns the workflow.</param>
    /// <param name="cancellationToken">Cancels the run, which then ends with <see cref="RunStatus.Cancelled"/>.</param>
    /// <returns>The run's events, as they happen.</returns>
    /// <exception cref="ArgumentException"><paramref name="workspaceId"/> is empty.</exception>
    public IAsyncEnumerable<RunEvent> RunAsync(WorkflowDocument workflow, string workspaceId, CancellationToken cancellationToken = default) =>
        RunAsync(workflow, workspaceId, RunOptions.Default, cancellationToken);

    /// <summary>
    /// Runs a workflow. The stream starts with <see cref="RunStarted"/> and always ends with <see cref="RunCompleted"/>:
    /// after the checks find errors (on a run, an unlinked required input is one), after a widget fails, when the run is
    /// cancelled, or when every widget has finished. A failure stops the run unless the failed widget feeds an input set
    /// to "If a source fails: continue" (R1.48): then the run goes on, widgets that still need the failed one are
    /// skipped (<see cref="WidgetSkipped"/>), and the inputs that continue get a warning (FCH4008). Failed and cancelled
    /// runs don't throw. Widget classes, their checks and data converters are trusted like the engine itself.
    /// </summary>
    /// <param name="workflow">The workflow to run.</param>
    /// <param name="workspaceId">The workspace that owns the workflow; widgets see it in <see cref="IWidgetContext.Run"/>.</param>
    /// <param name="options">Whether to reuse cached steps, and the one step to run again, if any.</param>
    /// <param name="cancellationToken">Cancels the run, which then ends with <see cref="RunStatus.Cancelled"/>.</param>
    /// <returns>The run's events, as they happen.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="workspaceId"/> is empty, <see cref="RunOptions.TargetWidgetId"/> isn't a widget of the workflow, or
    /// <see cref="RunOptions.RunId"/> is empty, longer than 64 characters or has white space.
    /// </exception>
    public IAsyncEnumerable<RunEvent> RunAsync(WorkflowDocument workflow, string workspaceId, RunOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(options);
        if (options.TargetWidgetId is { } target && !workflow.Widgets.Any(widget => widget.Id == target))
        {
            throw new ArgumentException($"The workflow has no widget \"{target}\".", nameof(options));
        }

        if (options.RunId is { } id && (id.Length is 0 or > 64 || id.Any(char.IsWhiteSpace)))
        {
            throw new ArgumentException("A run id has 1 to 64 characters and no white space.", nameof(options));
        }

        return RunCoreAsync(workflow, workspaceId, options, cancellationToken);
    }

    private async IAsyncEnumerable<RunEvent> RunCoreAsync(
        WorkflowDocument workflow, string workspaceId, RunOptions options, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Stopping a run, or a pause that reaches its limit, cancels it as the caller's token does (DEC-081, DEC-154).
        using var stopping = options.Control is { } control ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, control.Stopping) : null;
        cancellationToken = stopping?.Token ?? cancellationToken;
        var runId = options.RunId ?? Guid.NewGuid().ToString("N");
        var started = _time.GetTimestamp();
        EngineLog.RunStarted(_logger, runId, workflow.Id, workflow.Widgets.Count);
        yield return new RunStarted(runId, workflow.Id) { Mode = options.Mode, Sample = options.Sample };

        var (prepared, issues) = Prepare(workflow, options.TargetWidgetId);
        if (issues.Any(issue => issue.Severity == IssueSeverity.Error))
        {
            yield return Complete(runId, RunStatus.Failed, issues, started);
            yield break;
        }

        // Pinned widgets don't run, nor do the widgets that only feed them (DEC-091).
        var pinned = PinPlan.Pinned(prepared, options.Pins);
        var order = PinPlan.WithoutPinnedUpstream(prepared, pinned.Keys);

        var outputs = new Dictionary<(string WidgetId, string PortId), object>();
        var references = new RunReferences(
            _services.GetService(typeof(IWorkspaceReferences)) as IWorkspaceReferences, AllWidgets(order), outputs, options.ProjectVariables, options.Agents);
        var state = new RunState(
            runId,
            workspaceId,
            options,
            outputs,
            references,
            new RunServices(_services, _widgetServices, options.Inputs, runId, _logger) { Variables = references, Agents = options.Agents })
        {
            Pinned = pinned,
            ArtifactBudget = new RunArtifactBudget(_options.MaxArtifactBytesPerRun),
        };
        foreach (var widget in order)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                yield return Complete(runId, RunStatus.Cancelled, issues, started);
                yield break;
            }

            var steps = widget.OwnedFrame is { } frame
                ? _frames.RunAsync(state, frame, cancellationToken)
                : RunStepAsync(state, widget, frame: null, cancellationToken);
            await foreach (var step in steps.ConfigureAwait(false))
            {
                yield return step;
            }

            if (state.End is { } end)
            {
                yield return Complete(runId, end, issues, started);
                yield break;
            }
        }

        yield return Complete(runId, state.Status, issues, started);
    }

    // The outer blocks and every frame's members, so steps.<label> finds any widget that has run.
    private static List<AnalyzedWidget> AllWidgets(IReadOnlyList<AnalyzedWidget> order) =>
        [.. order.SelectMany(widget => widget.OwnedFrame is { } frame ? frame.Order.Prepend(widget) : [widget])];

    /// <summary>
    /// Runs one widget: skips it when a widget it needs failed (blocked) or when every link it depends on was not taken
    /// (DEC-074), otherwise executes it. Inside a frame, a failure fails the item instead of the run.
    /// </summary>
    /// <param name="state">The run.</param>
    /// <param name="widget">The widget.</param>
    /// <param name="frame">The frame the widget is a member of, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The step's events, as they happen.</returns>
    internal async IAsyncEnumerable<RunEvent> RunStepAsync(
        RunState state, AnalyzedWidget widget, FrameInfo? frame, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var incoming = Incoming(widget);
        if (SkipFor(state, widget, incoming) is { } skip)
        {
            if (skip.Kind == SkipKind.NotTaken)
            {
                state.NotTaken.Add(widget.Id);
            }
            else
            {
                state.Stopped.Add(widget.Id);
                state.Fail(frame);
            }

            yield return skip;
            yield break;
        }

        foreach (var source in incoming.Where(link => state.Stopped.Contains(link.From.Id)).Select(link => link.From).Distinct())
        {
            yield return new IssueRaised(widget.Id, ValidationIssue.Warning(
                IssueCodes.SourceFailedContinued,
                $"{widget.Label} ran without {source.Label}, which failed.",
                $"Fix {source.Label}, or set the input to \"wait\" so a failed source stops this widget."));
        }

        await foreach (var step in GateBeforeAsync(state, widget, cancellationToken).ConfigureAwait(false))
        {
            yield return step;
        }

        if (state.End is not null)
        {
            yield break;
        }

        yield return new WidgetStarted(widget.Id);
        state.WidgetRuns++;
        var result = new StrongBox<StepResult>();
        await foreach (var step in ExecuteLiveAsync(state, widget, StepExecutor.RunInfoFor(state, widget.Id), state.LoopKey, result, cancellationToken).ConfigureAwait(false))
        {
            yield return step;
        }

        foreach (var step in StepReport.Events(state, widget, frame, result.Value!.Outcome))
        {
            yield return step;
        }
    }

    /// <summary>
    /// Executes a widget's step and reports what it sends live; when it ends, takes its result into the run
    /// (<see cref="RunState.Take"/>), the one place a step's outputs and label are written, and sets <paramref name="result"/>.
    /// </summary>
    /// <param name="state">The run.</param>
    /// <param name="widget">The widget.</param>
    /// <param name="run">The run, workspace and widget ids.</param>
    /// <param name="loopKey">The frame item the step runs for, or <see langword="null"/>.</param>
    /// <param name="result">Receives what the step gave.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The step's live events.</returns>
    internal async IAsyncEnumerable<RunEvent> ExecuteLiveAsync(
        RunState state, AnalyzedWidget widget, RunInfo run, string? loopKey, StrongBox<StepResult> result, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var step in LiveAsync(state, () => _steps.ExecuteAsync(widget, run, state, loopKey, cancellationToken), result).ConfigureAwait(false))
        {
            yield return step;
        }

        state.Take(widget, result.Value!);
    }

    /// <summary>
    /// Waits before a widget when the run has a control and pauses there (DEC-081): a breakpoint set before it, or a
    /// step. The runner waits here rather than in the widget's lifecycle, so cached steps and frame owners (which ask
    /// for their items first) pause too, and the widget's time quota hasn't started. When the run is stopped, closed or
    /// waits too long, it sets <see cref="RunState.End"/>.
    /// </summary>
    /// <param name="state">The run.</param>
    /// <param name="widget">The widget the run may wait before.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The pause and how it ended, or nothing when the run doesn't wait.</returns>
    internal async IAsyncEnumerable<RunEvent> GateBeforeAsync(RunState state, AnalyzedWidget widget, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        const string before = WidgetBase.BreakpointBefore;
        if (state.Control is not { } control || !control.ShouldPause(before, widget.Node.Breakpoints?.Contains(before, StringComparer.Ordinal) == true))
        {
            yield break;
        }

        // The wait starts before the event goes out, so a step sent the moment the browser sees it finds the run waiting.
        var pause = new RunPaused(widget.Id, before) { Item = state.ItemIndex };
        // Continue with my edits (DEC-091): new properties for this widget get a save's checks before the run takes them.
        WidgetBase? edited = null;
        var waiting = control.WaitAsync(pause, cancellationToken, properties =>
        {
            var (fresh, errors) = PropertyCheck.Fresh(_catalog, widget.Descriptor, properties);
            edited = errors.Count == 0 ? fresh : edited;
            return errors;
        });
        yield return pause;
        ResumeKind? how = null;
        try
        {
            how = await waiting.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The page was closed while the run waited.
        }

        if (how == ResumeKind.Continue && control.TakeEdits() is { } edits && edited is not null)
        {
            widget.Edit(edits, edited);
        }

        if (how is { } resumed)
        {
            yield return new RunResumed(widget.Id, resumed);
            if (resumed == ResumeKind.TimedOut)
            {
                yield return control.TimedOutFailure(widget.Id);
            }
        }

        if (how is null or ResumeKind.Stop or ResumeKind.TimedOut)
        {
            state.End = RunStatus.Cancelled;
        }
    }

    /// <summary>
    /// Runs a step as a task and reports what it sends live while it runs (DEC-081): its trace entries, and its pauses at
    /// checkpoints, which must reach the browser while the widget waits. Then sets <paramref name="outcome"/>.
    /// </summary>
    /// <typeparam name="T">What the task gives: a step's result, or an owner's decision.</typeparam>
    /// <param name="state">The run.</param>
    /// <param name="execute">Starts the task.</param>
    /// <param name="outcome">Receives what the task gave.</param>
    /// <returns>The live events.</returns>
    internal static async IAsyncEnumerable<RunEvent> LiveAsync<T>(RunState state, Func<Task<T>> execute, StrongBox<T> outcome)
    {
        var channel = Channel.CreateUnbounded<RunEvent>(new UnboundedChannelOptions { SingleReader = true, AllowSynchronousContinuations = false });
        // An owner that calls a helper has a live step of its own (DEC-145): its channel comes back when this step ends.
        var outer = state.Live;
        state.Live = channel.Writer;
        Task<T> task;
        try
        {
            task = execute();
        }
        catch
        {
            state.Live = outer;
            throw;
        }

        _ = task.ContinueWith(
            static (_, writer) => ((ChannelWriter<RunEvent>)writer!).TryComplete(),
            channel.Writer,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        await foreach (var live in channel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            yield return live;
        }

        state.Live = outer;
        outcome.Value = await task.ConfigureAwait(false);
    }

    /// <summary>
    /// Why a widget doesn't run, or <see langword="null"/> when it does: a widget it needs failed or was skipped (blocked,
    /// unless the input continues), or it was not taken (<see cref="IsNotTaken"/>).
    /// </summary>
    /// <param name="state">The run.</param>
    /// <param name="widget">The widget.</param>
    /// <param name="incoming">The links it waits for (<see cref="Incoming"/>).</param>
    /// <returns>The skip to report, or <see langword="null"/>.</returns>
    internal static WidgetSkipped? SkipFor(RunState state, AnalyzedWidget widget, IReadOnlyList<ResolvedLink> incoming) =>
        incoming.FirstOrDefault(link => state.Stopped.Contains(link.From.Id) && !link.Continues) is { } blocked
            ? new WidgetSkipped(widget.Id, $"It needs {blocked.From.Label}, which failed or was skipped.")
            : IsNotTaken(state, widget, incoming) ? new WidgetSkipped(widget.Id, "The run went down another branch.") { Kind = SkipKind.NotTaken } : null;

    /// <summary>The links a widget waits for: a frame's owner never counts its own loop-back link.</summary>
    /// <param name="widget">The widget.</param>
    /// <returns>The links.</returns>
    internal static IReadOnlyList<ResolvedLink> Incoming(AnalyzedWidget widget) =>
        widget.OwnedFrame is { } frame ? [.. widget.Incoming.Where(link => !frame.IsInner(link))] : widget.Incoming;

    /// <summary>
    /// Whether a widget is skipped as not taken (DEC-074): it has links, and every one of them, or every link into one of
    /// its required inputs, is not taken. A link is not taken when it comes from a widget that was not taken, or from a
    /// branch output its widget left empty. Otherwise the widget runs with the links that were taken, so both exits of an
    /// If / Else can merge into one widget.
    /// </summary>
    private static bool IsNotTaken(RunState state, AnalyzedWidget widget, IReadOnlyList<ResolvedLink> incoming)
    {
        if (incoming.Count == 0)
        {
            return false;
        }

        bool NotTaken(ResolvedLink link) =>
            state.NotTaken.Contains(link.From.Id)
            || (link.FromPort.Branch && !state.Stopped.Contains(link.From.Id) && !state.Outputs.ContainsKey((link.From.Id, link.FromPort.Id)));

        return incoming.All(NotTaken)
            || widget.Descriptor.Inputs.Any(input => input.Required
                && incoming.Any(link => link.ToPort.Id == input.Id)
                && incoming.Where(link => link.ToPort.Id == input.Id).All(NotTaken));
    }

    /// <summary>Checks the run size and the workflow, returning the run order and the issues as a run sees them.</summary>
    private (IReadOnlyList<AnalyzedWidget> Order, IReadOnlyList<ValidationIssue> Issues) Prepare(WorkflowDocument workflow, string? target)
    {
        if (workflow.Widgets.Count > _options.MaxWidgetsPerRun)
        {
            var issue = ValidationIssue.Error(
                IssueCodes.TooManyWidgets,
                $"The workflow has {workflow.Widgets.Count} widgets, but a run can have at most {_options.MaxWidgetsPerRun}.",
                "Split it into smaller workflows, or ask an administrator to raise the limit on a run's widgets.");
            return ([], [issue.AtPath("widgets")]);
        }

        // On a run, every required input must be linked (docs/WORKFLOW_FORMAT.md §5).
        var analysis = WorkflowAnalysis.Create(workflow, _catalog);
        var issues = analysis.Issues
            .Select(issue => issue.Code == IssueCodes.RequiredInputNotLinked ? issue with { Severity = IssueSeverity.Error } : issue)
            .ToList();
        if (target is not null && analysis.Order.SelectMany(widget => widget.OwnedFrame?.Members ?? []).FirstOrDefault(member => member.Id == target) is { } inner)
        {
            // A widget inside a frame runs with its whole frame, once per item.
            target = inner.Frame!.Owner.Id;
        }

        return (target is null ? analysis.Order : Upstream(analysis.Order, target), issues);
    }

    /// <summary>"Run this step": the target and every widget it depends on, in run order.</summary>
    private static List<AnalyzedWidget> Upstream(IReadOnlyList<AnalyzedWidget> order, string target)
    {
        var needed = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<AnalyzedWidget>(order.Where(widget => widget.Id == target));
        while (pending.TryPop(out var widget))
        {
            if (needed.Add(widget.Id))
            {
                foreach (var link in widget.OuterIncoming)
                {
                    pending.Push(link.From.Frame?.Owner ?? link.From);
                }
            }
        }

        return [.. order.Where(widget => needed.Contains(widget.Id))];
    }

    private RunCompleted Complete(string runId, RunStatus status, IReadOnlyList<ValidationIssue> issues, long started)
    {
        var elapsed = (long)_time.GetElapsedTime(started).TotalMilliseconds;
        EngineLog.RunCompleted(_logger, runId, status, elapsed);
        return new RunCompleted(status, issues, elapsed);
    }
}
