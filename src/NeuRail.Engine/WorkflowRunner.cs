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
        var references = new RunReferences(_services.GetService(typeof(IWorkspaceReferences)) as IWorkspaceReferences, order, outputs);
        var timeoutSeconds = Math.Min(options.WidgetTimeoutSeconds ?? _options.WidgetTimeoutSeconds, _options.WidgetTimeoutSeconds);
        var stopped = new HashSet<string>(StringComparer.Ordinal);
        // A failure that every input after it absorbs with "continue" doesn't fail the run; a skipped widget does.
        var status = RunStatus.Succeeded;
        foreach (var widget in order)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                yield return Complete(runId, RunStatus.Cancelled, issues, started);
                yield break;
            }

            if (widget.Incoming.FirstOrDefault(link => stopped.Contains(link.From.Id) && !Continues(link)) is { } blocked)
            {
                stopped.Add(widget.Id);
                status = RunStatus.Failed;
                yield return new WidgetSkipped(widget.Id, $"It needs {blocked.From.Label}, which failed or was skipped.");
                continue;
            }

            foreach (var source in widget.Incoming.Where(link => stopped.Contains(link.From.Id)).Select(link => link.From).Distinct())
            {
                yield return new IssueRaised(widget.Id, ValidationIssue.Warning(
                    IssueCodes.SourceFailedContinued,
                    $"{widget.Label} ran without {source.Label}, which failed.",
                    $"Fix {source.Label}, or set the input to \"wait\" so a failed source stops this widget."));
            }

            yield return new WidgetStarted(widget.Id);
            var run = new RunInfo(runId, workspaceId, widget.Id);
            var useCache = options.UseCache && widget.Id != options.TargetWidgetId;
            var outcome = await ExecuteAsync(widget, run, outputs, references, useCache, timeoutSeconds, cancellationToken).ConfigureAwait(false);
            if (outcome.Status == RunStatus.Cancelled)
            {
                yield return Complete(runId, RunStatus.Cancelled, issues, started);
                yield break;
            }

            if (outcome.Status == RunStatus.Failed)
            {
                foreach (var issue in outcome.Advice)
                {
                    yield return new IssueRaised(widget.Id, issue);
                }

                yield return outcome.Failure!;
                stopped.Add(widget.Id);
                if (!widget.Outgoing.Any(Continues))
                {
                    yield return Complete(runId, RunStatus.Failed, issues, started);
                    yield break;
                }

                continue;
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

        yield return Complete(runId, status, issues, started);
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
                foreach (var link in widget.Incoming)
                {
                    pending.Push(link.From);
                }
            }
        }

        return [.. order.Where(widget => needed.Contains(widget.Id))];
    }

    private async Task<WidgetOutcome> ExecuteAsync(
        AnalyzedWidget widget,
        RunInfo run,
        Dictionary<(string WidgetId, string PortId), object> outputs,
        RunReferences references,
        bool useCache,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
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

        // A step that sends a key reaches a server each time, within the key's limits; a step that runs a tool or reads
        // or writes a document store acts on the world outside the run, whose state the key can't see. A step that
        // searches Knowledge reads a store's index too, and Chat also answers the Chat tab's message, which isn't an input.
        var cacheable = !fill.UsesKeys
            && !widget.Descriptor.Properties.Any(property => property.Editor is Editors.Tool or Editors.Store)
            && !widget.Descriptor.Inputs.Any(port => port.DataType == BuiltInDataTypes.Knowledge.Id);
        useCache &= cacheable;
        var inputs = RunWidgetContext.Inputs(widget, outputs);
        var settings = await references.StampSettingsAsync(widget, fill.Filled, cancellationToken).ConfigureAwait(false);
        var key = StepKey.Compute(run.WorkspaceId, widget, fill.Filled, inputs, settings);
        var started = _time.GetTimestamp();
        IReadOnlyList<ResultPublished> published;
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
                widget, outputs, _catalog.DataTypes, _services, _loggers.CreateLogger(widget.Widget.GetType()), run, _options.MaxOutputCharacters, references);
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
                    exception.Recommendation is null ? null : SecretRedactor.Redact(exception.Recommendation, references.Secrets));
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
                        : "Try again. If it keeps happening, ask whoever runs this NeuRail server to raise Flowchemy:Limits:WidgetTimeoutSeconds.");
            }
            finally
            {
                // A key the step was given never travels on: not downstream (also after a failure, for inputs that
                // continue), not in results, not in previews.
                RedactOutputs(widget, outputs, references.Secrets);
            }

            published = context.Published;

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
        };
        var advice = StepAdvisor.Advise(widget, inputTexts, [.. outputTexts.Select(output => (output.Id, output.Text))], fromCache ? 0 : elapsed, _options).ToList();
        advice.AddRange(StepAdvisor.AdviseTables(widget, [.. widget.Descriptor.Outputs
            .Where(port => outputs.ContainsKey((widget.Id, port.Id)))
            .Select(port => outputs[(widget.Id, port.Id)])]));
        return new WidgetOutcome(RunStatus.Succeeded, null, succeeded, published, advice);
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

    private static WidgetOutcome Failed(AnalyzedWidget widget, string message, string? recommendation) =>
        new(RunStatus.Failed, new WidgetFailed(widget.Id, message, recommendation));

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
    }
}
