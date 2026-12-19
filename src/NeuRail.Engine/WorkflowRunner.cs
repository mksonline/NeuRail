using System.Runtime.CompilerServices;
using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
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

    /// <summary>Creates a runner.</summary>
    /// <param name="catalog">The widget types workflows may use.</param>
    /// <param name="services">The services widgets get through <see cref="IWidgetContext.Services"/>.</param>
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
        var runId = Guid.NewGuid().ToString("N");
        var started = _time.GetTimestamp();
        EngineLog.RunStarted(_logger, runId, workflow.Id, workflow.Widgets.Count);
        yield return new RunStarted(runId, workflow.Id);

        var (order, issues) = Prepare(workflow, options.TargetWidgetId);
        if (issues.Any(issue => issue.Severity == IssueSeverity.Error))
        {
            yield return Complete(runId, RunStatus.Failed, issues, started);
            yield break;
        }

        var outputs = new Dictionary<(string WidgetId, string PortId), object>();
        var state = new RunState(
            runId,
            workspaceId,
            options,
            outputs,
            new RunReferences(_services.GetService(typeof(IWorkspaceReferences)) as IWorkspaceReferences, AllWidgets(order), outputs),
            new RunServices(_services, options.Inputs),
            Math.Min(options.WidgetTimeoutSeconds ?? _options.WidgetTimeoutSeconds, _options.WidgetTimeoutSeconds));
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
        if (incoming.FirstOrDefault(link => state.Stopped.Contains(link.From.Id) && !Continues(link)) is { } blocked)
        {
            state.Stopped.Add(widget.Id);
            state.Fail(frame);
            yield return new WidgetSkipped(widget.Id, $"It needs {blocked.From.Label}, which failed or was skipped.");
            yield break;
        }

        if (IsNotTaken(state, widget, incoming))
        {
            state.NotTaken.Add(widget.Id);
            yield return new WidgetSkipped(widget.Id, "The run went down another branch.") { Kind = SkipKind.NotTaken };
            yield break;
        }

        foreach (var source in incoming.Where(link => state.Stopped.Contains(link.From.Id)).Select(link => link.From).Distinct())
        {
            yield return new IssueRaised(widget.Id, ValidationIssue.Warning(
                IssueCodes.SourceFailedContinued,
                $"{widget.Label} ran without {source.Label}, which failed.",
                $"Fix {source.Label}, or set the input to \"wait\" so a failed source stops this widget."));
        }

        yield return new WidgetStarted(widget.Id);
        state.WidgetRuns++;
        var run = new RunInfo(state.RunId, state.WorkspaceId, widget.Id);
        var useCache = state.Options.UseCache && widget.Id != state.Options.TargetWidgetId;
        var outcome = await ExecuteAsync(widget, run, state, useCache, state.LoopKey, cancellationToken).ConfigureAwait(false);
        foreach (var step in Report(state, widget, frame, outcome))
        {
            yield return step;
        }
    }

    // A frame's owner never counts its own loop-back link as an input it waits for.
    private static IReadOnlyList<ResolvedLink> Incoming(AnalyzedWidget widget) =>
        widget.OwnedFrame is { } frame ? [.. widget.Incoming.Where(link => !frame.IsInner(link))] : widget.Incoming;

    /// <summary>The events for an executed widget's outcome, recording a failure in the run's state.</summary>
    private static IEnumerable<RunEvent> Report(RunState state, AnalyzedWidget widget, FrameInfo? frame, WidgetOutcome outcome)
    {
        if (outcome.Status == RunStatus.Cancelled)
        {
            state.End = RunStatus.Cancelled;
            yield break;
        }

        foreach (var trace in Traces(state, widget, outcome))
        {
            yield return trace;
        }

        if (outcome.Status == RunStatus.Failed)
        {
            foreach (var issue in outcome.Advice)
            {
                yield return new IssueRaised(widget.Id, issue);
            }

            yield return outcome.Failure!;
            state.Stopped.Add(widget.Id);
            if (!widget.Outgoing.Any(Continues))
            {
                state.Stop(frame);
            }

            yield break;
        }

        yield return outcome.Succeeded!;
        foreach (var result in outcome.Published)
        {
            yield return result;
        }

        foreach (var issue in outcome.Advice)
        {
            yield return new IssueRaised(widget.Id, issue);
        }
    }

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
        var incoming = Incoming(owner);
        var skip = incoming.FirstOrDefault(link => state.Stopped.Contains(link.From.Id) && !Continues(link)) is { } blocked
            ? new WidgetSkipped(owner.Id, $"It needs {blocked.From.Label}, which failed or was skipped.")
            : IsNotTaken(state, owner, incoming) ? new WidgetSkipped(owner.Id, "The run went down another branch.") { Kind = SkipKind.NotTaken } : null;
        if (skip is not null)
        {
            // The widgets inside are skipped the same way, so none of them looks as if it were still waiting.
            var notTaken = skip.Kind == SkipKind.NotTaken;
            foreach (var widget in frame.Order.Prepend(owner))
            {
                (notTaken ? state.NotTaken : state.Stopped).Add(widget.Id);
                yield return skip with { WidgetId = widget.Id };
            }

            if (!notTaken)
            {
                state.Fail(frame: null);
            }

            yield break;
        }

        yield return new WidgetStarted(owner.Id);
        state.WidgetRuns++;
        var run = new RunInfo(state.RunId, state.WorkspaceId, owner.Id);
        var context = new RunWidgetContext(
            owner, state.Outputs, _catalog.DataTypes, state.Services, _loggers.CreateLogger(owner.Widget.GetType()), run, _options.MaxOutputCharacters, state.References);
        var (items, refused) = GetItems(frame, context, state);
        if (refused is not null)
        {
            foreach (var step in Report(state, owner, frame: null, refused))
            {
                yield return step;
            }

            yield break;
        }

        var results = new List<FrameItemResult>(items!.Count);
        var itemType = owner.Descriptor.Outputs.First(port => port.Id == frame.Contract.ItemOutput.Id).DataType;
        var resultType = owner.Descriptor.Inputs.First(port => port.Id == frame.Contract.ResultInput.Id).DataType;
        long resultCharacters = 0;
        for (var index = 0; index < items.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                state.End = RunStatus.Cancelled;
                yield break;
            }

            yield return new IterationStarted(frame.Id, index);
            var item = items[index];
            ResetMembers(state, frame);
            state.Outputs[(owner.Id, frame.Contract.ItemOutput.Id)] = item;
            state.References.EnterItem(Text(item, itemType), index);
            state.LoopKey = $"{frame.Id}#{index}";
            state.ItemFailed = false;
            foreach (var member in frame.Order)
            {
                await foreach (var step in RunStepAsync(state, member, frame, cancellationToken).ConfigureAwait(false))
                {
                    yield return step;
                }

                if (state.End is not null)
                {
                    yield return new IterationCompleted(frame.Id, index, RunStatus.Cancelled);
                    yield break;
                }
            }

            var status = state.ItemFailed ? RunStatus.Failed : RunStatus.Succeeded;
            var result = owner.Incoming.FirstOrDefault(link => frame.Contains(link.From) && link.ToPort.Id == frame.Contract.ResultInput.Id) is { } back
                && state.Outputs.TryGetValue((back.From.Id, back.FromPort.Id), out var value)
                    ? back.Converter is null ? value : back.Converter.Convert(value)
                    : null;
            results.Add(new FrameItemResult(index, item, status, state.ItemFailed ? null : result));
            yield return new IterationCompleted(frame.Id, index, status);

            // The results are held until the last item, so their size is capped like one output's (security review).
            resultCharacters += state.ItemFailed || result is null ? 0 : Text(result, resultType).Length;
            if (resultCharacters > _options.MaxOutputCharacters)
            {
                EndItems(state, frame);
                var tooLarge = Failed(
                    owner,
                    $"{owner.Label}: the results of {index + 1} items passed {_options.MaxOutputCharacters:N0} characters, the most one step may give.",
                    "Make each item's result shorter, or give the frame fewer items.");
                foreach (var step in Report(state, owner, frame: null, tooLarge))
                {
                    yield return step;
                }

                yield break;
            }

            if (state.ItemFailed && !frame.Contract.ContinueWhenItemFails)
            {
                EndItems(state, frame);
                var failed = Failed(owner, $"{owner.Label}: item {index + 1} of {items.Count} failed.", "Fix the step that failed, or turn on \"Continue when an item fails\".");
                foreach (var step in Report(state, owner, frame: null, failed))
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
        }

        EndItems(state, frame);
        frame.Contract.Collect(results);
        var outcome = await ExecuteAsync(owner, run, state, useCache: false, loopKey: null, cancellationToken).ConfigureAwait(false);
        foreach (var step in Report(state, owner, frame: null, outcome))
        {
            yield return step;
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
            return (null, Failed(frame.Owner, SecretRedactor.Redact(exception.Message, state.References.Secrets), exception.Recommendation));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var reference = Guid.NewGuid().ToString("N")[..8];
            EngineLog.ItemsFailed(_logger, exception, state.RunId, frame.Owner.Descriptor.TypeId, frame.Owner.Id, reference);
            return (null, Failed(frame.Owner, $"{frame.Owner.Descriptor.Name} failed unexpectedly (reference: {reference}).", "Try again. If it keeps failing, give this reference to whoever runs this NeuRail server."));
        }

        string? problem = null;
        if (items.Count > _options.MaxItemsPerFrame)
        {
            problem = $"{frame.Owner.Label} has {items.Count:N0} items, but a run can repeat a frame at most {_options.MaxItemsPerFrame:N0} times.";
        }
        else if (state.WidgetRuns + ((long)items.Count * frame.Order.Count) > _options.MaxWidgetRunsPerRun)
        {
            problem = $"{frame.Owner.Label}'s {items.Count:N0} items would run {(long)items.Count * frame.Order.Count:N0} steps, but a run can have at most {_options.MaxWidgetRunsPerRun:N0}.";
        }

        if (problem is null)
        {
            return (items, null);
        }

        const string recommendation = "Give it a shorter list, or ask whoever runs this NeuRail server to raise Flowchemy:Limits:MaxItemsPerFrame or MaxWidgetRunsPerRun.";
        return (null, new WidgetOutcome(
            RunStatus.Failed,
            new WidgetFailed(frame.Owner.Id, problem, recommendation),
            Advice: [ValidationIssue.Error(IssueCodes.TooManyItems, problem, recommendation)]));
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
    }

    private static bool Continues(ResolvedLink link) => link.To.InputSettings(link.ToPort.Id).IfSourceFails == SourceFailure.Continue;

    /// <summary>Checks the run size and the workflow, returning the run order and the issues as a run sees them.</summary>
    private (IReadOnlyList<AnalyzedWidget> Order, IReadOnlyList<ValidationIssue> Issues) Prepare(WorkflowDocument workflow, string? target)
    {
        if (workflow.Widgets.Count > _options.MaxWidgetsPerRun)
        {
            var issue = ValidationIssue.Error(
                IssueCodes.TooManyWidgets,
                $"The workflow has {workflow.Widgets.Count} widgets, but a run can have at most {_options.MaxWidgetsPerRun}.",
                "Split it into smaller workflows, or ask whoever runs this NeuRail server to raise Flowchemy:Limits:MaxWidgetsPerRun.");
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

    private async Task<WidgetOutcome> ExecuteAsync(
        AnalyzedWidget widget,
        RunInfo run,
        RunState state,
        bool useCache,
        string? loopKey,
        CancellationToken cancellationToken)
    {
        var outputs = state.Outputs;
        var references = state.References;
        var timeoutSeconds = state.TimeoutSeconds;
        if (await CheckRequirementsAsync(widget, cancellationToken).ConfigureAwait(false) is { } missing)
        {
            return missing;
        }

        var fill = await references.FillAsync(widget, run, cancellationToken).ConfigureAwait(false);
        if (fill.Failure is { } failure)
        {
            EngineLog.ReferencesRefused(_logger, run.RunId, widget.Descriptor.TypeId, widget.Id, failure.Code);
            return new WidgetOutcome(
                RunStatus.Failed,
                new WidgetFailed(widget.Id, failure.Message, failure.Recommendation),
                Advice: [ValidationIssue.Error(failure.Code, failure.Message, failure.Recommendation ?? string.Empty)]);
        }

        if (!ReferenceEquals(fill.Bound, widget.Node.Properties)
            && WidgetPropertyBinder.Bind(widget.Widget, fill.Bound).FirstOrDefault(issue => issue.Severity == IssueSeverity.Error) is { } bindError)
        {
            return Failed(widget, $"{widget.Label}: {bindError.Message}", bindError.Recommendation);
        }

        // A query's fills are bound as parameters beside it (C4): the bound text has only @p1, @p2, ….
        foreach (var query in fill.Parameters.GroupBy(parameter => parameter.PropertyId))
        {
            WidgetPropertyBinder.SetQueryParameters(widget.Widget, query.Key, query.ToDictionary(parameter => parameter.Name, parameter => (object?)parameter.Value, StringComparer.Ordinal));
        }

        // A step that sends a key reaches a server each time, within the key's limits; a step that runs a tool or reads
        // or writes a document store acts on the world outside the run, whose state the key can't see. A step that
        // searches Knowledge reads a store's index too, and Chat also answers the Chat tab's message, which isn't an input.
        // A frame's owner gets its results outside its inputs, so its key can't see them. A widget that sets run
        // variables (Set Variable, Start) must run to set them, and Start reads the run's inputs, which no key holds.
        var cacheable = !fill.UsesKeys
            && widget.OwnedFrame is null
            && widget.Descriptor.VariablesProperty is null
            && !widget.Descriptor.Properties.Any(property => property.Editor is Editors.Tool or Editors.Store)
            && !widget.Descriptor.Inputs.Any(port => port.DataType == BuiltInDataTypes.Knowledge.Id);
        useCache &= cacheable;
        var inputs = RunWidgetContext.Inputs(widget, outputs);
        var settings = await references.StampSettingsAsync(widget, fill.Filled, cancellationToken).ConfigureAwait(false);
        if (loopKey is not null)
        {
            // Each item of a frame has its own steps (DEC-074).
            settings = [.. settings, "item=" + loopKey];
        }

        // A query's text holds only parameter names, so the values bound are part of the key.
        settings = [.. settings, .. fill.Parameters.Select(parameter => $"{parameter.PropertyId}.{parameter.Name}={parameter.Value}")];

        var key = StepKey.Compute(run.WorkspaceId, widget, fill.Filled, inputs, settings);
        var started = _time.GetTimestamp();
        IReadOnlyList<ResultPublished> published;
        IReadOnlyList<TraceEntry> traces = [];
        CachedStep? cached = null;
        var fromCache = useCache && _cache.TryGet(key, out cached);
        if (fromCache)
        {
            foreach (var (port, value) in cached!.Outputs)
            {
                outputs[(widget.Id, port)] = value;
            }

            published = cached.Published;
        }
        else
        {
            var context = new RunWidgetContext(
                widget, outputs, _catalog.DataTypes, state.Services, _loggers.CreateLogger(widget.Widget.GetType()), run, _options.MaxOutputCharacters, references);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                await widget.Widget.RunAsync(context, linked.Token).ConfigureAwait(false);
            }
            catch (WidgetException exception)
            {
                return Failed(
                    widget,
                    SecretRedactor.Redact(exception.Message, references.Secrets),
                    exception.Recommendation is null ? null : SecretRedactor.Redact(exception.Recommendation, references.Secrets),
                    context.Traces);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new WidgetOutcome(RunStatus.Cancelled);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                EngineLog.WidgetTimedOut(_logger, run.RunId, widget.Descriptor.TypeId, widget.Id, timeoutSeconds);
                return Failed(
                    widget,
                    $"{widget.Descriptor.Name} didn't finish within {timeoutSeconds} seconds.",
                    timeoutSeconds < _options.WidgetTimeoutSeconds
                        ? "Try again, or allow more time per widget in the project's Configuration."
                        : "Try again. If it keeps happening, ask whoever runs this NeuRail server to raise Flowchemy:Limits:WidgetTimeoutSeconds.",
                    context.Traces);
            }
            finally
            {
                // A key the step was given never travels on: not downstream (also after a failure, for inputs that
                // continue), not in results, not in previews.
                RedactOutputs(widget, outputs, references.Secrets);
            }

            published = context.Published;
            traces = context.Traces;

            if (cacheable)
            {
                _cache.Set(key, new CachedStep(
                    widget.Descriptor.Outputs
                        .Where(port => outputs.ContainsKey((widget.Id, port.Id)))
                        .ToDictionary(port => port.Id, port => outputs[(widget.Id, port.Id)], StringComparer.Ordinal),
                    published));
            }
        }

        var elapsed = (long)_time.GetElapsedTime(started).TotalMilliseconds;
        var inputTexts = inputs.Select(input => Text(input.Value, input.Link.ToPort.DataType)).ToList();
        var outputTexts = widget.Descriptor.Outputs
            .Where(port => outputs.ContainsKey((widget.Id, port.Id)))
            .Select(port => (port.Id, port.DataType, Text: SecretRedactor.Redact(Text(outputs[(widget.Id, port.Id)], port.DataType), references.Secrets)))
            .ToList();
        var succeeded = new WidgetSucceeded(
            widget.Id,
            [.. outputTexts.Select(output => new OutputPreview(output.Id, output.DataType, Preview(output.Text)))],
            elapsed)
        {
            Inputs = [.. inputs.Select((input, i) => new InputPreview(
                input.Link.ToPort.Id,
                input.Link.Name,
                input.Link.From.Id,
                input.Link.FromPort.Id,
                input.Link.ToPort.DataType,
                inputTexts[i].Length,
                Preview(inputTexts[i])))],
            FromCache = fromCache,
            Parameters = [.. fill.Parameters.Select(parameter => new ParameterPreview(
                "@" + parameter.Name, parameter.Filled, Preview(SecretRedactor.Redact(parameter.Value, references.Secrets))))],
        };
        var advice = StepAdvisor.Advise(widget, inputTexts, [.. outputTexts.Select(output => (output.Id, output.Text))], fromCache ? 0 : elapsed, _options).ToList();
        advice.AddRange(StepAdvisor.AdviseTables(widget, [.. widget.Descriptor.Outputs
            .Where(port => outputs.ContainsKey((widget.Id, port.Id)))
            .Select(port => outputs[(widget.Id, port.Id)])]));
        return new WidgetOutcome(RunStatus.Succeeded, null, succeeded, published, advice) { Traces = traces };
    }

    /// <summary>The value as text (converted when it isn't text); empty when the data type has no text form.</summary>
    private string Text(object value, string dataType) =>
        value as string ?? _catalog.DataTypes.FindConverter(dataType, BuiltInDataTypes.Text.Id)?.Convert(value) as string ?? string.Empty;

    /// <summary>The text redacted, then cut to the preview length without splitting a character.</summary>
    private string Preview(string text)
    {
        text = SecretRedactor.Redact(text);
        var length = _options.MaxPreviewLength;
        if (text.Length <= length)
        {
            return text;
        }

        if (char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return string.Concat(text.AsSpan(0, length), "…");
    }

    private RunCompleted Complete(string runId, RunStatus status, IReadOnlyList<ValidationIssue> issues, long started)
    {
        var elapsed = (long)_time.GetElapsedTime(started).TotalMilliseconds;
        EngineLog.RunCompleted(_logger, runId, status, elapsed);
        return new RunCompleted(status, issues, elapsed);
    }

    private static void RedactOutputs(AnalyzedWidget widget, Dictionary<(string WidgetId, string PortId), object> outputs, IReadOnlyCollection<string> secrets)
    {
        if (secrets.Count == 0)
        {
            return;
        }

        foreach (var port in widget.Descriptor.Outputs)
        {
            if (outputs.TryGetValue((widget.Id, port.Id), out var value) && value is string text)
            {
                outputs[(widget.Id, port.Id)] = SecretRedactor.Redact(text, secrets);
            }
        }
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
                var message = $"{widget.Label}: {problem.Message}";
                return new WidgetOutcome(
                    RunStatus.Failed,
                    new WidgetFailed(widget.Id, message, problem.Recommendation),
                    Advice: [ValidationIssue.Error(IssueCodes.RequirementMissing, message, problem.Recommendation)]);
            }
        }

        return null;
    }

    /// <summary>A step's trace entries as run events, until the run has <see cref="TraceEntry.MaxPerRun"/>; then one warning, then none.</summary>
    private static IEnumerable<RunEvent> Traces(RunState state, AnalyzedWidget widget, WidgetOutcome outcome)
    {
        foreach (var entry in outcome.Traces)
        {
            if (state.Traces < TraceEntry.MaxPerRun)
            {
                state.Traces++;
                yield return new TraceRaised(widget.Id, entry);
            }
            else if (state.Traces == TraceEntry.MaxPerRun)
            {
                state.Traces++;
                yield return new TraceRaised(widget.Id, TraceEntry.Create(
                    TraceKind.Warning, $"The trace stopped at {TraceEntry.MaxPerRun:N0} entries; the run goes on without it."));
            }
        }
    }

    private static WidgetOutcome Failed(AnalyzedWidget widget, string message, string? recommendation, IReadOnlyList<TraceEntry>? traces = null) =>
        new(RunStatus.Failed, new WidgetFailed(widget.Id, message, recommendation)) { Traces = traces ?? [] };

    /// <summary>What one run keeps while it goes through its widgets.</summary>
    private sealed class RunState(
        string runId, string workspaceId, RunOptions options, Dictionary<(string WidgetId, string PortId), object> outputs, RunReferences references, RunServices services, int timeoutSeconds)
    {
        public string RunId { get; } = runId;

        public string WorkspaceId { get; } = workspaceId;

        public RunOptions Options { get; } = options;

        public Dictionary<(string WidgetId, string PortId), object> Outputs { get; } = outputs;

        public RunReferences References { get; } = references;

        public RunServices Services { get; } = services;

        public int TimeoutSeconds { get; } = timeoutSeconds;

        /// <summary>Widgets that failed or were skipped as blocked: what needs them is blocked too.</summary>
        public HashSet<string> Stopped { get; } = new(StringComparer.Ordinal);

        /// <summary>Widgets skipped as not taken (DEC-074): links from them are not taken.</summary>
        public HashSet<string> NotTaken { get; } = new(StringComparer.Ordinal);

        /// <summary>How the run ends if it gets to the end: a failure that every input after it absorbs doesn't fail it; a blocked widget does.</summary>
        public RunStatus Status { get; private set; } = RunStatus.Succeeded;

        /// <summary>Set when the run must stop now, failed or cancelled.</summary>
        public RunStatus? End { get; set; }

        /// <summary>Whether a widget of the current frame item failed or was blocked.</summary>
        public bool ItemFailed { get; set; }

        /// <summary>The current frame item, for the step cache key; <see langword="null"/> outside a frame.</summary>
        public string? LoopKey { get; set; }

        /// <summary>How many widgets have started, counting frame members once per item (FCH4009).</summary>
        public long WidgetRuns { get; set; }

        /// <summary>How many trace entries the run has reported (DEC-070), up to one past the cap.</summary>
        public int Traces { get; set; }

        /// <summary>A widget was blocked: the run fails at the end, or, inside a frame, the item fails.</summary>
        public void Fail(FrameInfo? frame)
        {
            if (frame is null)
            {
                Status = RunStatus.Failed;
            }
            else
            {
                ItemFailed = true;
            }
        }

        /// <summary>A widget failed and nothing continues without it: the run stops now, or, inside a frame, the item fails.</summary>
        public void Stop(FrameInfo? frame)
        {
            if (frame is null)
            {
                End = RunStatus.Failed;
            }
            else
            {
                ItemFailed = true;
            }
        }
    }

    /// <summary>How one widget's execution ended.</summary>
    /// <param name="Status">Succeeded, failed or cancelled.</param>
    /// <param name="Failure">The event to report when it failed.</param>
    /// <param name="Succeeded">The event to report when it succeeded.</param>
    /// <param name="Published">The results it published when it succeeded.</param>
    /// <param name="Advice">The recommendations after it succeeded.</param>
    private sealed record WidgetOutcome(
        RunStatus Status,
        WidgetFailed? Failure = null,
        WidgetSucceeded? Succeeded = null,
        IReadOnlyList<ResultPublished>? Published = null,
        IReadOnlyList<ValidationIssue>? Advice = null)
    {
        public IReadOnlyList<ResultPublished> Published { get; } = Published ?? [];

        public IReadOnlyList<ValidationIssue> Advice { get; } = Advice ?? [];

        /// <summary>The trace entries the widget raised, secrets redacted.</summary>
        public IReadOnlyList<TraceEntry> Traces { get; init; } = [];
    }
}
