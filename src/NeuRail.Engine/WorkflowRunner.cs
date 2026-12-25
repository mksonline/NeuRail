using System.Runtime.CompilerServices;
using System.Threading.Channels;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Security;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace NeuRail.Engine;

/// <summary>
/// Runs workflows: checks them, orders their widgets and runs the widgets one at a time, streaming
/// <see cref="RunEvent"/>s (<c>docs/ARCHITECTURE.md</c> §6). Around each widget's sealed lifecycle
/// (<see cref="WidgetBase.RunAsync"/>) it resolves inputs, looks up the <see cref="StepCache"/>, applies the time and
/// output-size quotas, redacts previews and runs the step recommendations (DEC-044). Register it scoped with
/// <see cref="EngineServiceCollectionExtensions.AddNeuRailEngine"/>, so widgets get the services of the request that
/// started the run.
/// </summary>
public sealed class WorkflowRunner
{
    private readonly IWidgetCatalog _catalog;
    private readonly IServiceProvider _services;
    private readonly EngineOptions _options;
    private readonly TimeProvider _time;
    private readonly StepCache _cache;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _logger;
    private readonly IArtifactWorkspace? _artifacts;
    private readonly ISourceFingerprints? _fingerprints;
    private readonly ISourceTags? _sourceTags;
    private readonly HashSet<Type> _widgetServices;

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
        _cache = stepCache ?? new StepCache(timeProvider, options);
        _artifacts = services.GetService(typeof(IArtifactWorkspace)) as IArtifactWorkspace;
        _fingerprints = services.GetService(typeof(ISourceFingerprints)) as ISourceFingerprints;
        _sourceTags = services.GetService(typeof(ISourceTags)) as ISourceTags;
        _widgetServices = services.GetService(typeof(IEnumerable<WidgetServiceType>)) is IEnumerable<WidgetServiceType> listed
            ? [.. listed.Select(service => service.Type)]
            : [];
        _loggers = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggers.CreateLogger<WorkflowRunner>();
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
    /// <paramref name="workspaceId"/> is empty, or <see cref="RunOptions.TargetWidgetId"/> isn't a widget of the workflow.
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

        return RunCoreAsync(workflow, workspaceId, options, cancellationToken);
    }

    private async IAsyncEnumerable<RunEvent> RunCoreAsync(
        WorkflowDocument workflow, string workspaceId, RunOptions options, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Stopping a paused run, or its pause limit, cancels it like closing the page (DEC-081).
        using var stopping = options.Control is { } control ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, control.Stopping) : null;
        cancellationToken = stopping?.Token ?? cancellationToken;
        var runId = Guid.NewGuid().ToString("N");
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
        var state = new RunState(
            runId,
            workspaceId,
            options,
            outputs,
            new RunReferences(_services.GetService(typeof(IWorkspaceReferences)) as IWorkspaceReferences, AllWidgets(order), outputs),
            new RunServices(_services, _widgetServices, options.Inputs, runId, _logger))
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
                ? RunFrameAsync(state, frame, cancellationToken)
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
    private async IAsyncEnumerable<RunEvent> RunStepAsync(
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
        var run = RunInfoFor(state, widget.Id);
        var outcome = new StrongBox<WidgetOutcome>();
        await foreach (var step in LiveAsync(state, () => ExecuteAsync(widget, run, state, state.LoopKey, cancellationToken), outcome).ConfigureAwait(false))
        {
            yield return step;
        }

        foreach (var step in StepReport.Events(state, widget, frame, outcome.Value!))
        {
            yield return step;
        }
    }

    /// <summary>
    /// Waits before a widget when the run has a control and pauses there (DEC-081): a breakpoint set before it, or a
    /// step. The runner waits here rather than in the widget's lifecycle, so cached steps and frame owners (which ask
    /// for their items first) pause too, and the widget's time quota hasn't started. When the run is stopped, closed or
    /// waits too long, it sets <see cref="RunState.End"/>.
    /// </summary>
    private async IAsyncEnumerable<RunEvent> GateBeforeAsync(RunState state, AnalyzedWidget widget, [EnumeratorCancellation] CancellationToken cancellationToken)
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
    private static async IAsyncEnumerable<RunEvent> LiveAsync(RunState state, Func<Task<WidgetOutcome>> execute, StrongBox<WidgetOutcome> outcome)
    {
        var channel = Channel.CreateUnbounded<RunEvent>(new UnboundedChannelOptions { SingleReader = true, AllowSynchronousContinuations = false });
        // An owner that calls a helper has a live step of its own (DEC-145): its channel comes back when this step ends.
        var outer = state.Live;
        state.Live = channel.Writer;
        Task<WidgetOutcome> task;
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
    private static WidgetSkipped? SkipFor(RunState state, AnalyzedWidget widget, IReadOnlyList<ResolvedLink> incoming) =>
        incoming.FirstOrDefault(link => state.Stopped.Contains(link.From.Id) && !link.Continues) is { } blocked
            ? new WidgetSkipped(widget.Id, $"It needs {blocked.From.Label}, which failed or was skipped.")
            : IsNotTaken(state, widget, incoming) ? new WidgetSkipped(widget.Id, "The run went down another branch.") { Kind = SkipKind.NotTaken } : null;

    // A frame's owner never counts its own loop-back link as an input it waits for.
    private static IReadOnlyList<ResolvedLink> Incoming(AnalyzedWidget widget) =>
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

    /// <summary>
    /// Runs a frame (DEC-074): asks its owner for the items, runs the members once per item between
    /// <see cref="IterationStarted"/> and <see cref="IterationCompleted"/>, hands the owner the results and runs the owner's
    /// lifecycle. Items run one at a time; a failed item fails the owner unless it continues when an item fails.
    /// </summary>
    private async IAsyncEnumerable<RunEvent> RunFrameAsync(RunState state, FrameInfo frame, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var owner = frame.Owner;
        if (SkipFor(state, owner, Incoming(owner)) is { } skip)
        {
            foreach (var step in SkipFrame(state, frame, skip))
            {
                yield return step;
            }

            yield break;
        }

        await foreach (var step in GateBeforeAsync(state, owner, cancellationToken).ConfigureAwait(false))
        {
            yield return step;
        }

        if (state.End is not null)
        {
            yield break;
        }

        yield return new WidgetStarted(owner.Id);
        state.WidgetRuns++;
        var run = RunInfoFor(state, owner.Id);
        if (frame.CallsHelpers)
        {
            await foreach (var step in RunCallingOwnerAsync(state, frame, run, cancellationToken).ConfigureAwait(false))
            {
                yield return step;
            }

            yield break;
        }

        var ownerContext = CreateContext(owner, state, run);
        var (items, refused) = GetItems(frame, ownerContext, state);
        if (refused is not null)
        {
            foreach (var step in StepReport.Events(state, owner, frame: null, refused))
            {
                yield return step;
            }

            yield break;
        }

        // A repeat (R3.2) runs round after round: its first item comes from GetItems, the next from its decision.
        var repeat = frame.Contract as IRepeatFrameWidget;
        var count = repeat is null ? items!.Count : Rounds(repeat);
        var item = items!.Count > 0 ? items[0] : null;
        var results = new List<FrameItemResult>(count);
        var resultType = owner.Descriptor.Inputs.First(port => port.Id == frame.Contract.ResultInput.Id).DataType;
        long resultCharacters = 0;
        for (var index = 0; index < count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                state.End = RunStatus.Cancelled;
                yield break;
            }

            // The steps inside work on what reached the owner, so they take its label before they run (DEC-144). A
            // repeat's next item comes out of the round before, so what labelled that round counts too.
            SetLabel(owner, state, repeat is null ? ownerContext.Sensitivity : Labels.Max(ownerContext.Sensitivity, UpstreamLabel(owner, state)));
            await foreach (var step in RunItemAsync(state, frame, frame.Order, repeat is null ? items[index] : item!, index, results, cancellationToken).ConfigureAwait(false))
            {
                yield return step;
            }

            if (state.End is not null)
            {
                yield break;
            }

            // The results are held until the last item, so their size is capped like one output's (security review).
            var result = results[^1].Value;
            resultCharacters += result is null ? 0 : Text(result, resultType).Length;
            if (resultCharacters > _options.MaxOutputCharacters)
            {
                EndItems(state, frame);
                var tooLarge = WidgetOutcome.Failed(
                    owner,
                    $"{owner.Label}: the results of {index + 1} items passed {_options.MaxOutputCharacters:N0} characters, the most one step may give.",
                    "Make each item's result shorter, or give the frame fewer items.");
                foreach (var step in StepReport.Events(state, owner, frame: null, tooLarge))
                {
                    yield return step;
                }

                yield break;
            }

            if (state.ItemFailed && !frame.Contract.ContinueWhenItemFails)
            {
                EndItems(state, frame);
                var failed = WidgetOutcome.Failed(owner, $"{owner.Label}: item {index + 1} of {items.Count} failed.", "Fix the step that failed, or turn on \"Continue when an item fails\".");
                foreach (var step in StepReport.Events(state, owner, frame: null, failed))
                {
                    yield return step;
                }

                yield break;
            }

            if (state.ItemFailed)
            {
                yield return new IssueRaised(owner.Id, ValidationIssue.Warning(
                    IssueCodes.SourceFailedContinued,
                    $"{owner.Label} went on without item {index + 1}, which failed.",
                    "Fix the step that failed, or turn off \"Continue when an item fails\" so a failed item stops the run."));
            }

            if (repeat is null)
            {
                continue;
            }

            // After each round, the last one too (its verdict counts), the owner decides live, its trace lines streaming,
            // whether another one runs (DEC-094).
            var decided = new StrongBox<RoundDecision>();
            var deciding = new StrongBox<WidgetOutcome>();
            await foreach (var step in LiveAsync(state, () => DecideAsync(owner, repeat, ownerContext, results, decided, state, cancellationToken), deciding).ConfigureAwait(false))
            {
                yield return step;
            }

            if (deciding.Value!.Status != RunStatus.Succeeded)
            {
                EndItems(state, frame);
                if (deciding.Value.Status == RunStatus.Cancelled)
                {
                    state.End = RunStatus.Cancelled;
                    yield break;
                }

                foreach (var step in StepReport.Events(state, owner, frame: null, deciding.Value))
                {
                    yield return step;
                }

                yield break;
            }

            if (decided.Value!.Stop || index + 1 >= count)
            {
                break;
            }

            item = decided.Value.NextItem ?? results[^1].Item;
        }

        EndItems(state, frame);
        frame.Contract.Collect(results);
        var outcome = new StrongBox<WidgetOutcome>();
        await foreach (var step in LiveAsync(state, () => ExecuteAsync(owner, run, state, loopKey: null, cancellationToken), outcome).ConfigureAwait(false))
        {
            yield return step;
        }

        foreach (var step in StepReport.Events(state, owner, frame: null, outcome.Value!))
        {
            yield return step;
        }
    }

    /// <summary>
    /// Runs the owner of a frame that calls its helpers itself (R7.10, DEC-145): its lifecycle starts at once, and each
    /// helper runs inside it when the owner asks (<see cref="FrameCalls"/>). Helpers it never asked are not taken.
    /// </summary>
    private async IAsyncEnumerable<RunEvent> RunCallingOwnerAsync(RunState state, FrameInfo frame, RunInfo run, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var owner = frame.Owner;
        var outcome = new StrongBox<WidgetOutcome>();
        await foreach (var step in LiveAsync(state, () => ExecuteAsync(owner, run, state, loopKey: null, cancellationToken), outcome).ConfigureAwait(false))
        {
            yield return step;
        }

        EndItems(state, frame);
        if (outcome.Value!.Status != RunStatus.Cancelled)
        {
            foreach (var member in frame.Members.Where(member => !frame.Called.Contains(member)))
            {
                state.NotTaken.Add(member.Id);
                yield return new WidgetSkipped(member.Id, $"{owner.Label} didn't ask it.") { Kind = SkipKind.NotTaken };
            }
        }

        foreach (var step in StepReport.Events(state, owner, frame: null, outcome.Value))
        {
            yield return step;
        }
    }

    // Runs one helper for one task, inside its owner's step: an item of the frame with one widget in it.
    private async IAsyncEnumerable<RunEvent> RunHelperAsync(
        RunState state, FrameInfo frame, AnalyzedWidget helper, string task, int index, List<FrameItemResult> results, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        frame.Called.Add(helper);
        try
        {
            await foreach (var step in RunItemAsync(state, frame, [helper], task, index, results, cancellationToken).ConfigureAwait(false))
            {
                yield return step;
            }
        }
        finally
        {
            EndItems(state, frame);
        }
    }

    // A skipped frame's widgets inside are skipped the same way, so none of them looks as if it were still waiting.
    private static IEnumerable<RunEvent> SkipFrame(RunState state, FrameInfo frame, WidgetSkipped skip)
    {
        var notTaken = skip.Kind == SkipKind.NotTaken;
        foreach (var widget in frame.Order.Prepend(frame.Owner))
        {
            (notTaken ? state.NotTaken : state.Stopped).Add(widget.Id);
            yield return skip with { WidgetId = widget.Id };
        }

        if (!notTaken)
        {
            state.Fail(frame: null);
        }
    }

    /// <summary>
    /// Runs a frame's members, or the one helper its owner called, for one item, between <see cref="IterationStarted"/> and <see cref="IterationCompleted"/>,
    /// and adds the item's result to <paramref name="results"/>; when the run must end, it adds none.
    /// </summary>
    private async IAsyncEnumerable<RunEvent> RunItemAsync(
        RunState state, FrameInfo frame, IReadOnlyList<AnalyzedWidget> members, object item, int index, List<FrameItemResult> results, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var owner = frame.Owner;
        var itemType = owner.Descriptor.Outputs.First(port => port.Id == frame.Contract.ItemOutput.Id).DataType;
        var called = frame.CallsHelpers ? members[0] : null;
        yield return new IterationStarted(frame.Id, index) { WidgetId = called?.Id };
        ResetMembers(state, frame);
        state.Outputs[(owner.Id, frame.Contract.ItemOutput.Id)] = item;
        state.References.EnterItem(Text(item, itemType), index);
        state.LoopKey = $"{frame.Id}#{index}";
        state.ItemIndex = index;
        state.ItemFailed = false;
        long? input = null, output = null;
        string? problem = null;
        foreach (var member in members)
        {
            await foreach (var step in RunStepAsync(state, member, frame, cancellationToken).ConfigureAwait(false))
            {
                // The item's tokens, for a repeat's budget (DEC-094), summed from its steps' events.
                if (((step as WidgetSucceeded)?.Usage ?? (step as WidgetFailed)?.Usage) is { } usage)
                {
                    input = usage.InputTokens is { } i ? (input ?? 0) + i : input;
                    output = usage.OutputTokens is { } o ? (output ?? 0) + o : output;
                }

                // A called helper that fails has failed its task, whatever its links say about going on (DEC-145).
                state.ItemFailed |= called is not null && step is WidgetFailed;
                problem ??= step switch
                {
                    WidgetFailed failed => failed.Recommendation is null ? failed.Message : $"{failed.Message} {failed.Recommendation}",
                    WidgetSkipped { Kind: SkipKind.Blocked } blocked => blocked.Reason,
                    _ => null,
                };
                yield return step;
            }

            if (state.End is not null)
            {
                yield return new IterationCompleted(frame.Id, index, RunStatus.Cancelled);
                yield break;
            }
        }

        var status = state.ItemFailed ? RunStatus.Failed : RunStatus.Succeeded;
        var result = owner.Incoming.FirstOrDefault(link => (called is null ? frame.Contains(link.From) : link.From == called) && link.ToPort.Id == frame.Contract.ResultInput.Id) is { } back
            && state.Outputs.TryGetValue((back.From.Id, back.FromPort.Id), out var value)
                ? back.Converter is null ? value : back.Converter.Convert(value)
                : null;
        results.Add(new FrameItemResult(index, item, status, state.ItemFailed ? null : result)
        {
            Usage = input is null && output is null ? null : new ModelUsage(input, output),
            Problem = state.ItemFailed ? problem : null,
        });
        yield return new IterationCompleted(frame.Id, index, status);
    }

    // A repeat's rounds: what it asks for, at least 1, never past the frame caps (checked with its items).
    private int Rounds(IRepeatFrameWidget repeat) => Math.Clamp(repeat.MaxRounds, 1, Math.Max(_options.MaxItemsPerFrame, 1));

    // A repeat's decision after a round; a failure fails the owner the way a failed GetItems does.
    private async Task<WidgetOutcome> DecideAsync(
        AnalyzedWidget owner, IRepeatFrameWidget repeat, RunWidgetContext context, IReadOnlyList<FrameItemResult> rounds, StrongBox<RoundDecision> decided,
        RunState state, CancellationToken cancellationToken)
    {
        try
        {
            decided.Value = await repeat.AfterRoundAsync(context, rounds, cancellationToken).ConfigureAwait(false);
            return new WidgetOutcome(RunStatus.Succeeded);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return WidgetOutcome.Cancelled;
        }
        catch (WidgetException exception)
        {
            return WidgetOutcome.Failed(owner, exception, state.References.Secrets);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var reference = Guid.NewGuid().ToString("N")[..8];
            EngineLog.ItemsFailed(_logger, exception, state.RunId, owner.Descriptor.TypeId, owner.Id, reference);
            return WidgetOutcome.Failed(owner, $"{owner.Descriptor.Name} failed unexpectedly (reference: {reference}).", "Try again. If it keeps failing, give this reference to whoever runs this NeuRail server.");
        }
    }

    /// <summary>Asks a frame's owner for its items and checks them against the caps (FCH4009).</summary>
    private (IReadOnlyList<object>? Items, WidgetOutcome? Refused) GetItems(FrameInfo frame, RunWidgetContext context, RunState state)
    {
        IReadOnlyList<object> items;
        try
        {
            items = frame.Contract.GetItems(context);
        }
        catch (WidgetException exception)
        {
            return (null, WidgetOutcome.Failed(frame.Owner, exception, state.References.Secrets));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var reference = Guid.NewGuid().ToString("N")[..8];
            EngineLog.ItemsFailed(_logger, exception, state.RunId, frame.Owner.Descriptor.TypeId, frame.Owner.Id, reference);
            return (null, WidgetOutcome.Failed(frame.Owner, $"{frame.Owner.Descriptor.Name} failed unexpectedly (reference: {reference}).", "Try again. If it keeps failing, give this reference to whoever runs this NeuRail server."));
        }

        // A repeat is checked for every round it may run, not only its first item.
        var count = frame.Contract is IRepeatFrameWidget repeat ? Math.Max(repeat.MaxRounds, 1) : items.Count;
        string? problem = null;
        if (count > _options.MaxItemsPerFrame)
        {
            problem = $"{frame.Owner.Label} has {count:N0} items, but a run can repeat a frame at most {_options.MaxItemsPerFrame:N0} times.";
        }
        else if (state.WidgetRuns + ((long)count * frame.Order.Count) > _options.MaxWidgetRunsPerRun)
        {
            problem = $"{frame.Owner.Label}'s {count:N0} items would run {(long)count * frame.Order.Count:N0} steps, but a run can have at most {_options.MaxWidgetRunsPerRun:N0}.";
        }

        return problem is null
            ? (items, null)
            : (null, WidgetOutcome.Refused(
                frame.Owner,
                IssueCodes.TooManyItems,
                problem,
                "Give it a shorter list, or ask an administrator to raise the limit on a loop's items or on a run's widget runs."));
    }

    // Each item starts clean: no outputs, failures or not-taken marks from the item before.
    private static void ResetMembers(RunState state, FrameInfo frame)
    {
        foreach (var member in frame.Members)
        {
            state.Stopped.Remove(member.Id);
            state.NotTaken.Remove(member.Id);
            foreach (var port in member.Descriptor.Outputs)
            {
                state.Outputs.Remove((member.Id, port.Id));
            }
        }
    }

    // After the last item, nothing inside the frame stays readable outside it: only the owner's results.
    private static void EndItems(RunState state, FrameInfo frame)
    {
        ResetMembers(state, frame);
        state.Outputs.Remove((frame.Owner.Id, frame.Contract.ItemOutput.Id));
        state.References.LeaveItem();
        state.LoopKey = null;
        state.ItemIndex = null;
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

    /// <summary>The context one widget runs with.</summary>
    // Which run, workspace and widget this is, with the run's mode and sample (DEC-089).
    private static RunInfo RunInfoFor(RunState state, string widgetId) =>
        new(state.RunId, state.WorkspaceId, widgetId) { Mode = state.Options.Mode, Sample = state.Options.Sample };

    private RunWidgetContext CreateContext(AnalyzedWidget widget, RunState state, RunInfo run, StepTimeout? timeout = null, PreparedStep? step = null) =>
        new(widget, state, _catalog.DataTypes, _loggers.CreateLogger(widget.Widget.GetType()), run, _options.MaxOutputCharacters, _options.MaxPreviewLength)
        {
            Timeout = timeout,
            Upstream = UpstreamLabel(widget, state),
            Scope = step is not null && state.Options.Project is { } project ? Scope(widget, state, project, step) : null,
            ArtifactWorkspace = _artifacts,
            Fingerprints = _fingerprints,
            SourceTags = _sourceTags,
            Refresh = Refreshes(state, widget),
            Budget = widget.Frame is { CallsHelpers: true } ? state.HelperBudget : null,
        };

    // A refresh reaches kept artifacts too (DEC-107): with reuse off for every step, with Run this step for its target.
    // The same two cases skip the step cache (CacheBypassFor).
    private static bool Refreshes(RunState state, AnalyzedWidget widget) =>
        !state.Options.UseCache || (widget.Id == state.Options.TargetWidgetId && state.Options.TargetMode == RunTargetMode.RunThisStep);

    // The highest label of the steps linked into a widget (DEC-099): labels never fall along a link. A widget inside a
    // frame can read the item without a link ({{item}}), so the frame's owner counts as linked (DEC-144).
    private static Core.Data.Sensitivity? UpstreamLabel(AnalyzedWidget widget, RunState state) => widget.Incoming
        .Select(link => link.From.Id)
        .Concat(widget.Frame is { } frame ? [frame.Owner.Id] : [])
        .Select(id => state.Labels.TryGetValue(id, out var label) ? label : (Core.Data.Sensitivity?)null)
        .Aggregate((Core.Data.Sensitivity?)null, Labels.Max);

    // Records a step's label for the steps after it.
    private static void SetLabel(AnalyzedWidget widget, RunState state, Core.Data.Sensitivity? label)
    {
        if (label is { } known)
        {
            state.Labels[widget.Id] = known;
        }
    }

    // A cached step's label from its recorded reads, asked of the stores again (a store may have been relabelled since).
    private async Task<Core.Data.Sensitivity?> CachedLabelAsync(AnalyzedWidget widget, RunState state, IReadOnlyList<SourceRead> reads, CancellationToken cancellationToken)
    {
        var label = UpstreamLabel(widget, state);
        if (reads.Count > 0 && state.Services.Host(typeof(IDocumentStores)) is IDocumentStores stores)
        {
            foreach (var store in reads.Select(read => read.Store).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                label = Labels.Max(label, await stores.SensitivityAsync(store, cancellationToken).ConfigureAwait(false));
            }
        }

        return label;
    }

    /// <summary>
    /// The node a step keeps its artifacts under (DEC-092): defined by its type, version and filled properties, except
    /// its corrections (DEC-093), which apply after the frozen answers and so never make them again.
    /// </summary>
    private static ArtifactScope Scope(AnalyzedWidget widget, RunState state, RunProject project, PreparedStep step) => new(
        state.WorkspaceId,
        project,
        widget.Id,
        widget.Label,
        widget.Descriptor.TypeId,
        widget.Descriptor.Version,
        ScopedArtifactStore.DefinitionHash(
            widget.Descriptor.TypeId,
            widget.Descriptor.Version,
            ScopedArtifactStore.WithoutCorrections(step.Fill.Filled, widget.Descriptor.Properties.Where(property => property.Editor == Editors.Overrides).Select(property => property.Id))));

    /// <summary>Prepares a widget's step, takes it from the cache or runs the widget, then builds its outcome.</summary>
    private async Task<WidgetOutcome> ExecuteAsync(
        AnalyzedWidget widget,
        RunInfo run,
        RunState state,
        string? loopKey,
        CancellationToken cancellationToken)
    {
        if (state.Pinned.TryGetValue(widget.Id, out var pins))
        {
            return PinnedOutcome(widget, state, pins);
        }

        var (step, refused) = await PrepareAsync(widget, run, state, loopKey, cancellationToken).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var started = _time.GetTimestamp();
        var bypass = CacheBypassFor(state, widget, step!);
        var result = await InvokeAsync(widget, run, state, step!, bypass == CacheBypass.None, cancellationToken).ConfigureAwait(false);
        var why = Why(state, widget, step!, bypass, result, loopKey);
        if (result.Outcome.Status != RunStatus.Succeeded)
        {
            return result.Outcome.Failure is { } failure
                ? result.Outcome with { Failure = failure with { Usage = result.Usage, Why = why } }
                : result.Outcome;
        }

        result = result with { Why = why };

        // A step's time leaves out its pauses, so a breakpoint doesn't make it look slow.
        return Succeeded(widget, state, step!, result, (long)(_time.GetElapsedTime(started) - result.Paused).TotalMilliseconds);
    }

    /// <summary>
    /// Why the step ran or was reused (DEC-091), and keeps its key parts for the next step's answer: a bypass says why
    /// it couldn't be reused, a miss what changed since the widget's last step.
    /// </summary>
    private StepWhy Why(RunState state, AnalyzedWidget widget, PreparedStep step, CacheBypass bypass, StepResult result, string? loopKey)
    {
        var fromCache = result.FromCache;
        var widgetKey = string.Join('\u001f', state.WorkspaceId, state.Options.Scope, widget.Id, loopKey ?? string.Empty);
        var why = bypass switch
        {
            CacheBypass.CacheOff => new StepWhy(StepWhyKind.CacheOff),
            CacheBypass.Target => new StepWhy(StepWhyKind.RunThisStep),
            CacheBypass.NotCacheable => new StepWhy(StepWhyKind.NotCacheable),
            CacheBypass.Breakpoint => new StepWhy(StepWhyKind.Breakpoint),
            _ when fromCache => new StepWhy(StepWhyKind.CacheHit),
            _ when result.ChangedRead is { } read => new StepWhy(StepWhyKind.Changed) { Changed = [read] },
            _ when result.NotKept => new StepWhy(StepWhyKind.NotCacheable),
            _ => _cache.WhyMissed(widgetKey, step.Key.Parts),
        };
        _cache.RememberParts(widgetKey, step.Key.Parts);
        return why;
    }

    /// <summary>Why a step can't come from the cache this time, or <see cref="CacheBypass.None"/> when it can.</summary>
    private static CacheBypass CacheBypassFor(RunState state, AnalyzedWidget widget, PreparedStep step)
    {
        if (!state.Options.UseCache)
        {
            return CacheBypass.CacheOff;
        }

        // "Run this step" always runs its target; "Run to here" lets it come from the cache.
        if (Refreshes(state, widget))
        {
            return CacheBypass.Target;
        }

        if (!step.Cacheable)
        {
            return CacheBypass.NotCacheable;
        }

        // While a control is attached, a widget with a breakpoint, or one being stepped into, runs even when its step is
        // cached, so its checkpoints are reached (DEC-081).
        return state.Control is { StopsAtBreakpoints: true } control && (widget.Node.Breakpoints is { Count: > 0 } || control.SteppingInto)
            ? CacheBypass.Breakpoint
            : CacheBypass.None;
    }

    /// <summary>
    /// The work before a widget runs: its requirements, its references filled and bound, and its step key. Returns a
    /// failed outcome instead when a requirement is missing or a reference is refused.
    /// </summary>
    private async Task<(PreparedStep? Step, WidgetOutcome? Refused)> PrepareAsync(
        AnalyzedWidget widget, RunInfo run, RunState state, string? loopKey, CancellationToken cancellationToken)
    {
        var references = state.References;
        // A plan preview renders nothing (DEC-089), so a widget with a draft profile runs its plan stage without the
        // programs that render it (FFmpeg for Doodle Video, DEC-097).
        var planOnly = run.Mode == RunMode.PlanPreview && widget.Descriptor.DraftProfile is not null;
        if (!planOnly && await CheckRequirementsAsync(widget, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            return (null, missing);
        }

        var fill = await references.FillAsync(widget, run, cancellationToken).ConfigureAwait(false);
        if (fill.Failure is { } failure)
        {
            EngineLog.ReferencesRefused(_logger, run.RunId, widget.Descriptor.TypeId, widget.Id, failure.Code);
            return (null, WidgetOutcome.Refused(widget, failure.Code, failure.Message, failure.Recommendation, failure.Property));
        }

        if (!ReferenceEquals(fill.Bound, widget.Node.Properties)
            && WidgetPropertyBinder.Bind(widget.Widget, fill.Bound).FirstOrDefault(issue => issue.Severity == IssueSeverity.Error) is { } bindError)
        {
            return (null, WidgetOutcome.Failed(widget, $"{widget.Label}: {bindError.Message}", bindError.Recommendation, bindError.Code, bindError.Path));
        }

        // A query's fills are bound as parameters beside it (C4): the bound text has only @p1, @p2, ….
        foreach (var query in fill.Parameters.GroupBy(parameter => parameter.PropertyId))
        {
            WidgetPropertyBinder.SetQueryParameters(widget.Widget, query.Key, query.ToDictionary(parameter => parameter.Name, parameter => (object?)parameter.Value, StringComparer.Ordinal));
        }

        // A step that sends a key reaches a server each time, within the key's limits; a step that acts outside the run
        // (a tool, an HTTP write) must act each time (DEC-136). A step with a store property may be kept only when
        // its reads were recorded and it wrote nothing (DEC-092, checked after it runs). A step that searches Knowledge
        // reads a store's index, which isn't fingerprinted, and Chat also answers the Chat tab's message, which isn't an input.
        // A frame's owner gets its results outside its inputs, so its key can't see them. A widget that sets run
        // variables (Set Variable, Start) must run to set them, and Start reads the run's inputs, which no key holds.
        // A helper's answer depends on what was left of the budget it shares (DEC-145), which no key holds either.
        var cacheable = !fill.UsesKeys
            && widget.OwnedFrame is null
            && widget.Frame is not { CallsHelpers: true }
            && widget.Descriptor.VariablesProperty is null
            && !widget.Widget.ActsOutsideRun
            && !widget.Descriptor.Inputs.Any(port => port.DataType == BuiltInDataTypes.Knowledge.Id);
        var inputs = RunWidgetContext.Inputs(widget, state.Outputs);
        var settings = await references.StampSettingsAsync(widget, fill.Filled, cancellationToken).ConfigureAwait(false);
        if (loopKey is not null)
        {
            // Each item of a frame has its own steps (DEC-074).
            settings = [.. settings, "item=" + loopKey];
        }

        // A widget that drafts differently keeps its draft and final steps apart; others share them (DEC-089).
        if (widget.Descriptor.DraftProfile is not null && run.Mode != RunMode.Final)
        {
            settings = [.. settings, "mode=" + run.Mode];
        }

        // What a step keeps carries its upstream steps' label (DEC-099), so a higher label upstream makes it again.
        if (UpstreamLabel(widget, state) is { } upstream)
        {
            settings = [.. settings, "label=" + upstream];
        }

        // A query's text holds only parameter names, so the values bound are part of the key.
        settings = [.. settings, .. fill.Parameters.Select(parameter => $"{parameter.PropertyId}.{parameter.Name}={parameter.Value}")];
        var key = StepKey.Compute(run.WorkspaceId, widget, fill.Filled, inputs, settings);
        return (new PreparedStep(fill, inputs, key, cacheable && key.Complete), null);
    }

    /// <summary>
    /// Takes the step's outputs from the cache, or runs the widget's lifecycle within its time quota and caches what it
    /// gave. A succeeded outcome carries only the published results and trace entries; <see cref="Succeeded"/> adds the rest.
    /// </summary>
    private async Task<StepResult> InvokeAsync(
        AnalyzedWidget widget, RunInfo run, RunState state, PreparedStep step, bool useCache, CancellationToken cancellationToken)
    {
        var outputs = state.Outputs;
        var references = state.References;
        string? changedRead = null;
        if (useCache && _cache.TryGet(step.Key.Key, out var cached))
        {
            // A step that read stores is reused only while each read is as it was (DEC-092).
            changedRead = await ChangedReadAsync(state, cached.Reads, cancellationToken).ConfigureAwait(false);

            // A store relabelled since leaves the step's artifacts labelled wrong, so it runs again (DEC-099).
            var label = changedRead is null ? await CachedLabelAsync(widget, state, cached.Reads, cancellationToken).ConfigureAwait(false) : null;
            if (changedRead is null && label != cached.Label)
            {
                changedRead = "store-label";
            }

            if (changedRead is null)
            {
                foreach (var (port, value) in cached.Outputs)
                {
                    outputs[(widget.Id, port)] = value;
                }

                SetLabel(widget, state, label);
                IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> reused = [.. cached.Artifacts.Select(artifact => (artifact, ArtifactRole.Reused))];
                await RecordUsesAsync(state, run, widget, reused).ConfigureAwait(false);
                TraceArtifacts(state, widget, reused);
                return new StepResult(true, new WidgetOutcome(RunStatus.Succeeded, Published: cached.Published), TimeSpan.Zero, Usage: null) { Reported = cached.Reported };
            }
        }

        // The server's limit depends on the widget (DEC-142, DEC-143); the project's own time per widget can only lower it.
        var serverSeconds = _options.TimeoutSecondsOf(widget.Descriptor, widget.Node.Properties);
        var timeoutSeconds = Math.Min(state.Options.WidgetTimeoutSeconds ?? serverSeconds, serverSeconds);
        using var timeout = new StepTimeout(TimeSpan.FromSeconds(timeoutSeconds), _time);
        var context = CreateContext(widget, state, run, timeout, step);
        if (widget.OwnedFrame is { CallsHelpers: true } frame)
        {
            context.Calls = new FrameCalls(
                state, frame, context, (index, helper, task, results) => RunHelperAsync(state, frame, helper, task, index, results, cancellationToken), _options.MaxItemsPerFrame, _options.MaxWidgetRunsPerRun, cancellationToken);
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            await widget.Widget.RunAsync(context, linked.Token).ConfigureAwait(false);
        }
        catch (WidgetException exception)
        {
            // What the step made before it stopped stays in its lineage, and the issues it reported (such as a rejected
            // guess, FCH6007) are raised with the failure (DEC-093).
            await RecordUsesAsync(state, run, widget, context.ArtifactUses.Uses).ConfigureAwait(false);
            TraceArtifacts(state, widget, context.ArtifactUses.Uses);
            var failed = FailureText.Of(widget, exception, references.Secrets);
            return new StepResult(false, new WidgetOutcome(RunStatus.Failed, failed, Advice: context.Reported), timeout.Paused, context.Usage.Total);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new StepResult(false, WidgetOutcome.Cancelled, timeout.Paused, context.Usage.Total);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            EngineLog.WidgetTimedOut(_logger, run.RunId, widget.Descriptor.TypeId, widget.Id, timeoutSeconds);
            return new StepResult(false, WidgetOutcome.Failed(
                widget,
                $"{widget.Descriptor.Name} didn't finish within {timeoutSeconds} seconds.",
                timeoutSeconds < serverSeconds
                    ? "Try again, or allow more time per widget in the project's Configuration."
                    : "Try again. If it keeps happening, ask an administrator to raise the time limit of a widget.",
                IssueCodes.WidgetTimedOut), timeout.Paused, context.Usage.Total);
        }
        finally
        {
            context.Calls?.End();

            // Also when it failed: the owner that called it reads why (DEC-145).
            if (widget.Frame is { CallsHelpers: true })
            {
                SetLabel(widget, state, context.Sensitivity);
            }

            // A key the step was given never travels on: not downstream (also after a failure, for inputs that
            // continue), not in results, not in previews.
            StepReport.RedactOutputs(widget, outputs, references.Secrets);
        }

        var uses = context.ArtifactUses.Uses;
        await RecordUsesAsync(state, run, widget, uses).ConfigureAwait(false);
        TraceArtifacts(state, widget, uses);
        SetLabel(widget, state, context.Sensitivity);

        // A store widget is kept only when its reads were recorded and it wrote nothing (DEC-092).
        var reads = context.Reads.Reads;
        var kept = step.Cacheable && context.Reads.Cacheable
            && (reads.Count > 0 || !widget.Descriptor.Properties.Any(property => property.Editor is Editors.Store));
        if (kept)
        {
            _cache.Set(step.Key.Key, new CachedStep(
                widget.Descriptor.Outputs
                    .Where(port => outputs.ContainsKey((widget.Id, port.Id)))
                    .ToDictionary(port => port.Id, port => outputs[(widget.Id, port.Id)], StringComparer.Ordinal),
                context.Published)
            {
                Reads = reads,
                Label = context.Sensitivity,
                Artifacts = [.. uses.Select(use => use.Artifact)],
                Reported = context.Reported,
            });
        }

        return new StepResult(false, new WidgetOutcome(RunStatus.Succeeded, Published: context.Published), timeout.Paused, context.Usage.Total)
        {
            Reported = context.Reported,
            ChangedRead = changedRead,
            NotKept = step.Cacheable && !kept,
        };
    }

    /// <summary>
    /// The first of a cached step's reads that changed (DEC-092): files first, so a changed file is named rather than its
    /// folder; <see langword="null"/> when every read is as it was.
    /// </summary>
    private async Task<string?> ChangedReadAsync(RunState state, IReadOnlyList<SourceRead> reads, CancellationToken cancellationToken)
    {
        if (reads.Count == 0)
        {
            return null;
        }

        if (state.Services.Host(typeof(IDocumentStores)) is not IDocumentStores stores)
        {
            return reads[0].Label;
        }

        var checker = new SourceChecker(stores, _fingerprints, _sourceTags, state.WorkspaceId);
        foreach (var read in reads.OrderBy(read => read.Kind))
        {
            if (!await checker.UnchangedAsync(read, cancellationToken).ConfigureAwait(false))
            {
                return read.Label;
            }
        }

        return null;
    }

    /// <summary>
    /// Tells the Live Terminal what a step touched (spec §10, DEC-093): one trace entry with the counts per role and the
    /// display ids under <see cref="ArtifactTrace"/>'s keys, one per line; nothing when the step used no artifact.
    /// </summary>
    private static void TraceArtifacts(RunState state, AnalyzedWidget widget, IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> uses)
    {
        if (uses.Count == 0)
        {
            return;
        }

        var roles = new[] { (ArtifactRole.Read, ArtifactTrace.Read, "read"), (ArtifactRole.Reused, ArtifactTrace.Reused, "reused"), (ArtifactRole.Produced, ArtifactTrace.Produced, "produced") };
        var details = new Dictionary<string, string>(StringComparer.Ordinal);
        var counts = new List<string>();
        foreach (var (role, key, word) in roles)
        {
            var names = uses.Where(use => use.Role == role).Select(use => use.Artifact.Name).ToList();
            if (names.Count > 0)
            {
                counts.Add($"{word} {names.Count}");
                details[key] = SecretText.Redact(string.Join('\n', names.Take(ArtifactTrace.MaxIdsPerRole)), state.References.Secrets);
            }
        }

        state.Trace(widget.Id, TraceEntry.Create(TraceKind.Output, string.Join(" · ", counts), details));
    }

    /// <summary>Records what a step used (DEC-092); a failure to record is logged, never the step's failure.</summary>
    private async Task RecordUsesAsync(RunState state, RunInfo run, AnalyzedWidget widget, IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> uses)
    {
        if (uses.Count == 0 || _artifacts is null)
        {
            return;
        }

        var at = _time.GetUtcNow();
        var stepId = state.LoopKey is { } item ? $"{widget.Id}#{item}" : widget.Id;
        try
        {
            await _artifacts.RecordUsesAsync(state.WorkspaceId, [.. uses.Select(use => new ArtifactUse(run.RunId, stepId, use.Artifact.Id, use.Role, at))], CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            EngineLog.ArtifactUsesNotRecorded(_logger, run.RunId, widget.Id, exception);
        }
    }

    /// <summary>A succeeded step's outcome: previews of its inputs, outputs and query parameters, and the step recommendations.</summary>
    private WidgetOutcome Succeeded(AnalyzedWidget widget, RunState state, PreparedStep step, StepResult result, long elapsed)
    {
        var fromCache = result.FromCache;
        var outputs = state.Outputs;
        var secrets = state.References.Secrets;
        var inputTexts = step.Inputs.Select(input => Text(input.Value, input.Link.ToPort.DataType)).ToList();
        var outputTexts = widget.Descriptor.Outputs
            .Where(port => outputs.ContainsKey((widget.Id, port.Id)))
            .Select(port => (port.Id, port.DataType, Text: SecretText.Redact(Text(outputs[(widget.Id, port.Id)], port.DataType), secrets)))
            .ToList();
        var succeeded = new WidgetSucceeded(
            widget.Id,
            [.. outputTexts.Select(output => new OutputPreview(output.Id, output.DataType, Preview(output.Text)) { FileId = FileIdOf(outputs[(widget.Id, output.Id)]) })],
            elapsed)
        {
            Inputs = [.. step.Inputs.Select((input, i) => new InputPreview(
                input.Link.ToPort.Id,
                input.Link.Name,
                input.Link.From.Id,
                input.Link.FromPort.Id,
                input.Link.ToPort.DataType,
                inputTexts[i].Length,
                Preview(inputTexts[i])))],
            FromCache = fromCache,
            Usage = result.Usage,
            Why = result.Why,
            Parameters = [.. step.Fill.Parameters.Select(parameter => new ParameterPreview(
                "@" + parameter.Name, parameter.Filled, Preview(SecretText.Redact(parameter.Value, secrets))))],
        };
        // Only outputs with a text form can be empty text: a table source has none, so its "" isn't "sent nothing".
        var advice = StepAdvisor.Advise(
            widget,
            inputTexts,
            [.. outputTexts.Where(output => HasText(outputs[(widget.Id, output.Id)], output.DataType)).Select(output => (output.Id, output.Text))],
            fromCache ? 0 : elapsed,
            _options).ToList();
        advice.AddRange(StepAdvisor.AdviseTables(widget, [.. step.Inputs.Select(input => input.Value)], [.. widget.Descriptor.Outputs
            .Where(port => outputs.ContainsKey((widget.Id, port.Id)))
            .Select(port => outputs[(widget.Id, port.Id)])]));

        // What the widget reported itself (Q7) wins over the engine's advice with the same code.
        var reported = result.Reported;
        advice.RemoveAll(issue => reported.Any(own => own.Code == issue.Code));
        advice.AddRange(reported);
        return new WidgetOutcome(RunStatus.Succeeded, null, succeeded, result.Outcome.Published, advice);
    }

    // A file output's artifact id, for the run panel's download (DEC-099).
    private static string? FileIdOf(object value) => value is FileLink file ? file.Id : null;

    /// <summary>A pinned widget's step (DEC-091): its outputs are the pins, it reports them as previews, and it didn't run.</summary>
    private WidgetOutcome PinnedOutcome(AnalyzedWidget widget, RunState state, Dictionary<string, object> pins)
    {
        foreach (var (port, value) in pins)
        {
            state.Outputs[(widget.Id, port)] = value;
        }

        var secrets = state.References.Secrets;
        var succeeded = new WidgetSucceeded(
            widget.Id,
            [.. widget.Descriptor.Outputs.Where(port => pins.ContainsKey(port.Id))
                .Select(port => new OutputPreview(port.Id, port.DataType, Preview(SecretText.Redact(Text(pins[port.Id], port.DataType), secrets))) { FileId = FileIdOf(pins[port.Id]) })],
            0)
        {
            Why = new StepWhy(StepWhyKind.Pinned),
        };
        return new WidgetOutcome(RunStatus.Succeeded, null, succeeded);
    }

    private string Text(object value, string dataType) => StepReport.Text(_catalog.DataTypes, value, dataType);

    private bool HasText(object value, string dataType) =>
        value is string || _catalog.DataTypes.FindConverter(dataType, BuiltInDataTypes.Text.Id) is not null;

    private string Preview(string text) => StepReport.Preview(text, _options.MaxPreviewLength);

    private RunCompleted Complete(string runId, RunStatus status, IReadOnlyList<ValidationIssue> issues, long started)
    {
        var elapsed = (long)_time.GetElapsedTime(started).TotalMilliseconds;
        EngineLog.RunCompleted(_logger, runId, status, elapsed);
        return new RunCompleted(status, issues, elapsed);
    }

    private async Task<WidgetOutcome?> CheckRequirementsAsync(AnalyzedWidget widget, CancellationToken cancellationToken)
    {
        if (widget.Descriptor.Requirements.Count == 0 || _services.GetService(typeof(IRequirementChecker)) is not IRequirementChecker checker)
        {
            return null;
        }

        foreach (var requirement in widget.Descriptor.Requirements.Where(requirement => !requirement.Optional))
        {
            if (await checker.CheckAsync(requirement, cancellationToken).ConfigureAwait(false) is { } problem)
            {
                return WidgetOutcome.Refused(widget, IssueCodes.RequirementMissing, $"{widget.Label}: {problem.Message}", problem.Recommendation);
            }
        }

        return null;
    }

    /// <summary>A step ready to run: its references filled, its inputs and its cache key.</summary>
    /// <param name="Fill">The filled references.</param>
    /// <param name="Inputs">The linked values, before Combine.</param>
    /// <param name="Key">The step cache key and the labelled parts it was hashed from.</param>
    /// <param name="Cacheable">Whether the step's result may be cached and reused.</param>
    private sealed record PreparedStep(RunReferences.FillResult Fill, List<(ResolvedLink Link, object Value)> Inputs, StepKeyParts Key, bool Cacheable);

    /// <summary>What taking a step from the cache or running it gave: the one place a step's facts travel to its outcome.</summary>
    /// <param name="FromCache">Whether the outputs came from the cache.</param>
    /// <param name="Outcome">The outcome: succeeded with its published results, or failed or cancelled.</param>
    /// <param name="Paused">How long the step waited at its checkpoints, left out of its time.</param>
    /// <param name="Usage">The tokens its model calls reported (DEC-091); <see langword="null"/> from the cache or without calls.</param>
    private sealed record StepResult(bool FromCache, WidgetOutcome Outcome, TimeSpan Paused, ModelUsage? Usage)
    {
        /// <summary>Why it ran or was reused (DEC-091), added once the outcome is known.</summary>
        public StepWhy? Why { get; init; }

        /// <summary>The issues the widget reported (Q7), or those of the cached step it was reused from.</summary>
        public IReadOnlyList<ValidationIssue> Reported { get; init; } = [];

        /// <summary>The read that changed since its cached step (DEC-092), when that is why it ran.</summary>
        public string? ChangedRead { get; init; }

        /// <summary>Whether a step that could be cached wasn't kept: it wrote to a store or read what can't be fingerprinted.</summary>
        public bool NotKept { get; init; }
    }

    /// <summary>Why a step can't come from the cache this time.</summary>
    private enum CacheBypass
    {
        /// <summary>It can.</summary>
        None,

        /// <summary>The run was started with the cache off.</summary>
        CacheOff,

        /// <summary>It is the target of "Run this step", which always runs.</summary>
        Target,

        /// <summary>Its result is never cached: it acts outside the run, uses a key or a store, searches Knowledge, owns a frame, works for a frame's owner or sets variables.</summary>
        NotCacheable,

        /// <summary>It has a breakpoint, or is being stepped into, while the run can pause.</summary>
        Breakpoint,
    }
}
