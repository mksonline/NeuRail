using NeuRail.Core.Artifacts;
using NeuRail.Core.Catalog;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Security;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>
/// Executes one step (AR-F23): prepares it (requirements, references, the step key), takes it from the
/// <see cref="StepCache"/> or runs the widget's sealed lifecycle within its time quota, and builds its outcome. It
/// returns a <see cref="StepResult"/> and writes nothing into the run's outputs or labels itself; the runner does, with
/// <see cref="RunState.Take"/>.
/// </summary>
/// <param name="catalog">The widget types and data types.</param>
/// <param name="services">The host's services, for the requirement checker.</param>
/// <param name="options">The limits.</param>
/// <param name="time">The clock for timeouts and timings.</param>
/// <param name="cache">The step cache shared by the host's runs.</param>
/// <param name="loggers">Creates each widget's logger.</param>
/// <param name="logger">The engine's logger.</param>
/// <param name="uses">Records and traces what a step did with artifacts.</param>
internal sealed class StepExecutor(
    IWidgetCatalog catalog,
    IServiceProvider services,
    EngineOptions options,
    TimeProvider time,
    StepCache cache,
    ILoggerFactory loggers,
    ILogger logger,
    ArtifactUses uses)
{
    private readonly ISourceFingerprints? _fingerprints = services.GetService(typeof(ISourceFingerprints)) as ISourceFingerprints;
    private readonly ISourceTags? _sourceTags = services.GetService(typeof(ISourceTags)) as ISourceTags;

    /// <summary>
    /// Runs one helper of a frame for one task, inside its owner's step (DEC-145): the run, the frame, the helper, the
    /// task, its position and the list its result is added to. Set by the runner once its frame runner exists.
    /// </summary>
    public Func<RunState, FrameInfo, AnalyzedWidget, string, int, List<FrameItemResult>, CancellationToken, IAsyncEnumerable<RunEvent>>? RunHelper { get; set; }

    /// <summary>Which run, workspace and widget a step is, with the run's mode and sample (DEC-089).</summary>
    /// <param name="state">The run.</param>
    /// <param name="widgetId">The widget.</param>
    /// <returns>The step's run information.</returns>
    public static RunInfo RunInfoFor(RunState state, string widgetId) =>
        new(state.RunId, state.WorkspaceId, widgetId) { Mode = state.Options.Mode, Sample = state.Options.Sample };

    /// <summary>
    /// The context of a frame's owner before its step, for its items and its rounds' decisions. It reads the run's
    /// outputs as they are and, unlike a step's context, writes straight into them: it runs on the runner's own path,
    /// between steps.
    /// </summary>
    /// <param name="widget">The frame's owner.</param>
    /// <param name="state">The run.</param>
    /// <param name="run">The run, workspace and widget ids.</param>
    /// <returns>The context.</returns>
    public RunWidgetContext OwnerContext(AnalyzedWidget widget, RunState state, RunInfo run) => CreateContext(widget, state, run, timeout: null, step: null);

    /// <summary>Prepares a widget's step, takes it from the cache or runs the widget, then builds its outcome.</summary>
    /// <param name="widget">The widget.</param>
    /// <param name="run">The run, workspace and widget ids.</param>
    /// <param name="state">The run, read for the step's inputs; the step writes none of its results into it.</param>
    /// <param name="loopKey">The frame item the step runs for, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the step.</param>
    /// <returns>What the step gave.</returns>
    public async Task<StepResult> ExecuteAsync(
        AnalyzedWidget widget,
        RunInfo run,
        RunState state,
        string? loopKey,
        CancellationToken cancellationToken)
    {
        if (state.Pinned.TryGetValue(widget.Id, out var pins))
        {
            var pinned = Pinned(widget, state, pins);
            return pinned with { Outcome = await ShowAsync(widget, state, pinned.Outcome, pins, cancellationToken).ConfigureAwait(false) };
        }

        var (step, refused) = await PrepareAsync(widget, run, state, loopKey, cancellationToken).ConfigureAwait(false);
        if (refused is not null)
        {
            return new StepResult(refused);
        }

        var started = time.GetTimestamp();
        var bypass = CacheBypassFor(state, widget, step!);
        var invoked = await InvokeAsync(widget, run, state, step!, loopKey, bypass == CacheBypass.None, cancellationToken).ConfigureAwait(false);
        var why = Why(state, widget, step!, bypass, invoked, loopKey);
        if (invoked.Outcome.Status != RunStatus.Succeeded)
        {
            var outcome = invoked.Outcome.Failure is { } failure
                ? invoked.Outcome with { Failure = failure with { Usage = invoked.Usage, Why = why } }
                : invoked.Outcome;
            return new StepResult(outcome) { Outputs = invoked.Outputs, Label = invoked.Label };
        }

        invoked = invoked with { Why = why };

        // A step's time leaves out its pauses, so a breakpoint doesn't make it look slow.
        var elapsed = (long)(time.GetElapsedTime(started) - invoked.Paused).TotalMilliseconds;
        var succeeded = await ShowAsync(widget, state, Succeeded(widget, state, step!, invoked, elapsed), invoked.Outputs, cancellationToken).ConfigureAwait(false);
        return new StepResult(succeeded) { Outputs = invoked.Outputs, Label = invoked.Label };
    }

    /// <summary>
    /// The step's results as its node wants them shown (R9.4): nothing when it is off (a chat's answer stays, since the
    /// conversation keeps it), what the widget published under the node's name, or the outputs of
    /// <see cref="AnalyzedWidget.Shown"/> as text. It runs after the cache, so a reused step shows its result too and a new
    /// name needs no new step.
    /// </summary>
    private async Task<WidgetOutcome> ShowAsync(
        AnalyzedWidget widget, RunState state, WidgetOutcome outcome, IReadOnlyDictionary<string, object> outputs, CancellationToken cancellationToken)
    {
        var settings = widget.Node.Result;
        if (settings?.Show == false)
        {
            return outcome with { Published = [.. outcome.Published.Where(result => result.DataType == BuiltInDataTypes.Answer.Id)] };
        }

        var named = settings?.Outputs is { Count: > 0 };
        if (outcome.Published is { Count: > 0 } own && !named)
        {
            return await NameAsync(string.IsNullOrWhiteSpace(settings?.Name) ? null : settings.Name.Trim()).ConfigureAwait(false) is { } title
                ? outcome with { Published = [own[0] with { Title = title }, .. own.Skip(1)] }
                : outcome;
        }

        var results = new List<ResultPublished>(outcome.Published);
        foreach (var shown in widget.Shown)
        {
            if (!outputs.TryGetValue(shown.Port.Id, out var value) || !HasText(value, shown.Port.DataType))
            {
                continue;
            }

            var text = SecretText.Redact(Text(value, shown.Port.DataType), state.References.Secrets);
            if (shown.Asked || text.Length > 0)
            {
                results.Add(new ResultPublished(widget.Id, await NameAsync(shown.Name).ConfigureAwait(false), BuiltInDataTypes.Text.Id, text));
            }
        }

        return outcome with { Published = results };

        async Task<string?> NameAsync(string? name) =>
            await state.References.FillNameAsync(name, cancellationToken).ConfigureAwait(false) is { } filled ? SecretText.Redact(filled, state.References.Secrets) : null;
    }

    private RunWidgetContext CreateContext(AnalyzedWidget widget, RunState state, RunInfo run, StepTimeout? timeout, PreparedStep? step) =>
        new(widget, state, catalog.DataTypes, loggers.CreateLogger(widget.Widget.GetType()), run, options.MaxOutputCharacters, options.MaxPreviewLength)
        {
            Timeout = timeout,
            Given = step?.Inputs,
            Written = step is null ? null : new Dictionary<string, object>(StringComparer.Ordinal),
            Upstream = StepLabels.Upstream(widget, state),
            Scope = step is not null && state.Options.Project is { } project ? ArtifactUses.Scope(widget, state, project, step.Fill.Filled) : null,
            ArtifactWorkspace = uses.Workspace,
            Fingerprints = _fingerprints,
            SourceTags = _sourceTags,
            Refresh = Refreshes(state, widget),
            Budget = widget.Frame is { CallsHelpers: true } ? state.HelperBudget : null,
        };

    // A refresh reaches kept artifacts too (DEC-107): with reuse off for every step, with Run this step for its target.
    // The same two cases skip the step cache (CacheBypassFor).
    private static bool Refreshes(RunState state, AnalyzedWidget widget) =>
        !state.Options.UseCache || (widget.Id == state.Options.TargetWidgetId && state.Options.TargetMode == RunTargetMode.RunThisStep);

    /// <summary>
    /// Why the step ran or was reused (DEC-091), and keeps its key parts for the next step's answer: a bypass says why
    /// it couldn't be reused, a miss what changed since the widget's last step.
    /// </summary>
    private StepWhy Why(RunState state, AnalyzedWidget widget, PreparedStep step, CacheBypass bypass, Invocation invoked, string? loopKey)
    {
        var fromCache = invoked.FromCache;
        var widgetKey = string.Join('\u001f', state.WorkspaceId, state.Options.Scope, widget.Id, loopKey ?? string.Empty);
        var why = bypass switch
        {
            CacheBypass.CacheOff => new StepWhy(StepWhyKind.CacheOff),
            CacheBypass.Target => new StepWhy(StepWhyKind.RunThisStep),
            CacheBypass.NotCacheable => new StepWhy(StepWhyKind.NotCacheable),
            CacheBypass.Breakpoint => new StepWhy(StepWhyKind.Breakpoint),
            _ when fromCache => new StepWhy(StepWhyKind.CacheHit),
            _ when invoked.ChangedRead is { } read => new StepWhy(StepWhyKind.Changed) { Changed = [read] },
            _ when invoked.NotKept => new StepWhy(StepWhyKind.NotCacheable),
            _ => cache.WhyMissed(widgetKey, step.Key.Parts),
        };
        cache.RememberParts(widgetKey, step.Key.Parts);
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
            EngineLog.ReferencesRefused(logger, run.RunId, widget.Descriptor.TypeId, widget.Id, failure.Code);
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
        // What a Hub is linked to may search the Hub's knowledge and answers the Chat tab too (DEC-173); with no Hub
        // linked, it is kept as any other step. A Hub itself is kept when no Knowledge is linked to it and its agent
        // lists no tool: its Brief, its texts and its agent are in its key, and its table reads are recorded.
        var cacheable = !fill.UsesKeys
            && widget.OwnedFrame is null
            && widget.Frame is not { CallsHelpers: true }
            && widget.Descriptor.VariablesProperty is null
            && !widget.Widget.ActsOutsideRun
            && !widget.Descriptor.MayAsk(fill.Filled, state.Options.Agents)
            && !widget.LinkedAgents().Any(name => Core.Model.AgentDefinition.Find(state.Options.Agents, name) is { HasTools: true })
            && !widget.Incoming.Any(link => link.ToPort.DataType == BuiltInDataTypes.Knowledge.Id || link.FromPort.DataType == BuiltInDataTypes.Hub.Id);
        var inputs = RunWidgetContext.Inputs(widget, state.Outputs);
        var settings = await references.StampSettingsAsync(widget, fill.Filled, cancellationToken, inputs.Select(input => input.Value)).ConfigureAwait(false);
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
        if (StepLabels.Upstream(widget, state) is { } upstream)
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
    private async Task<Invocation> InvokeAsync(
        AnalyzedWidget widget, RunInfo run, RunState state, PreparedStep step, string? loopKey, bool useCache, CancellationToken cancellationToken)
    {
        var references = state.References;
        string? changedRead = null;
        if (useCache && cache.TryGet(step.Key.Key, out var cached))
        {
            // A step that read stores is reused only while each read is as it was (DEC-092).
            changedRead = await ChangedReadAsync(state, cached.Reads, cancellationToken).ConfigureAwait(false);

            // A store relabelled since leaves the step's artifacts labelled wrong, so it runs again (DEC-099).
            var label = changedRead is null ? await StepLabels.CachedAsync(widget, state, cached.Reads, cancellationToken).ConfigureAwait(false) : null;
            if (changedRead is null && label != cached.Label)
            {
                changedRead = "store-label";
            }

            if (changedRead is null)
            {
                IReadOnlyList<(ArtifactRef Artifact, ArtifactRole Role)> reused = [.. cached.Artifacts.Select(artifact => (artifact, ArtifactRole.Reused))];
                await uses.NoteAsync(state, run, widget, loopKey, reused).ConfigureAwait(false);
                return new Invocation(true, new WidgetOutcome(RunStatus.Succeeded, Published: cached.Published), TimeSpan.Zero, Usage: null)
                {
                    Outputs = cached.Outputs,
                    Label = label,
                    Reported = cached.Reported,
                };
            }
        }

        // The server's limit depends on the widget (DEC-142, DEC-143); the project's own time per widget can only lower it.
        var serverSeconds = options.TimeoutSecondsOf(widget.Descriptor, widget.Node.Properties, state.Options.Agents, widget.LinkedAgents());
        var timeoutSeconds = Math.Min(state.Options.WidgetTimeoutSeconds ?? serverSeconds, serverSeconds);
        using var timeout = new StepTimeout(TimeSpan.FromSeconds(timeoutSeconds), time);
        var context = CreateContext(widget, state, run, timeout, step);
        if (widget.OwnedFrame is { CallsHelpers: true } frame && RunHelper is { } runHelper)
        {
            context.Calls = new FrameCalls(
                state, frame, context, (index, helper, task, results) => runHelper(state, frame, helper, task, index, results, cancellationToken), options.MaxItemsPerFrame, options.MaxWidgetRunsPerRun, cancellationToken);
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        Invocation? stopped = null;
        try
        {
            await widget.Widget.RunAsync(context, linked.Token).ConfigureAwait(false);
        }
        catch (WidgetException exception)
        {
            // What the step made before it stopped stays in its lineage, and the issues it reported (such as a rejected
            // guess, FCH6007) are raised with the failure (DEC-093).
            await uses.NoteAsync(state, run, widget, loopKey, context.ArtifactUses.Uses).ConfigureAwait(false);
            var failed = FailureText.Of(widget, exception, references.Secrets);
            stopped = new Invocation(false, new WidgetOutcome(RunStatus.Failed, failed, Advice: context.Reported), timeout.Paused, context.Usage.Total);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopped = new Invocation(false, WidgetOutcome.Cancelled, timeout.Paused, context.Usage.Total);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            EngineLog.WidgetTimedOut(logger, run.RunId, widget.Descriptor.TypeId, widget.Id, timeoutSeconds);
            stopped = new Invocation(false, WidgetOutcome.Failed(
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

            // A key the step was given never travels on: not downstream (also after a failure, for inputs that
            // continue), not in results, not in previews.
            StepReport.RedactOutputs(context.Written!, references.Secrets);
        }

        // The step is over: what it set is copied, so nothing that still holds its context can change its result.
        var written = new Dictionary<string, object>(context.Written!, StringComparer.Ordinal);
        if (stopped is not null)
        {
            // The label also when it failed: the owner that called a helper reads why (DEC-145).
            return stopped with { Outputs = written, Label = widget.Frame is { CallsHelpers: true } ? context.Sensitivity : null };
        }

        var used = context.ArtifactUses.Uses;
        await uses.NoteAsync(state, run, widget, loopKey, used).ConfigureAwait(false);

        // A store widget is kept only when its reads were recorded and it wrote nothing (DEC-092).
        var reads = context.Reads.Reads;
        var kept = step.Cacheable && context.Reads.Cacheable
            && (reads.Count > 0 || !widget.Descriptor.Properties.Any(property => property.Editor is Editors.Store));
        if (kept)
        {
            cache.Set(step.Key.Key, new CachedStep(
                widget.Outputs
                    .Where(port => written.ContainsKey(port.Id))
                    .ToDictionary(port => port.Id, port => written[port.Id], StringComparer.Ordinal),
                context.Published)
            {
                Reads = reads,
                Label = context.Sensitivity,
                Artifacts = [.. used.Select(use => use.Artifact)],
                Reported = context.Reported,
            });
        }

        return new Invocation(false, new WidgetOutcome(RunStatus.Succeeded, Published: context.Published), timeout.Paused, context.Usage.Total)
        {
            Outputs = written,
            Label = context.Sensitivity,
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

    /// <summary>A succeeded step's outcome: previews of its inputs, outputs and query parameters, and the step recommendations.</summary>
    private WidgetOutcome Succeeded(AnalyzedWidget widget, RunState state, PreparedStep step, Invocation invoked, long elapsed)
    {
        var fromCache = invoked.FromCache;
        var outputs = invoked.Outputs;
        var secrets = state.References.Secrets;
        var inputTexts = step.Inputs.Select(input => Text(input.Value, input.Link.ToPort.DataType)).ToList();
        var outputTexts = widget.Outputs
            .Where(port => outputs.ContainsKey(port.Id))
            .Select(port => (port.Id, port.DataType, Text: SecretText.Redact(Text(outputs[port.Id], port.DataType), secrets)))
            .ToList();
        var succeeded = new WidgetSucceeded(
            widget.Id,
            [.. outputTexts.Select(output => new OutputPreview(output.Id, output.DataType, Preview(output.Text)) { FileId = FileIdOf(outputs[output.Id]) })],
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
            Usage = invoked.Usage,
            Why = invoked.Why,
            Parameters = [.. step.Fill.Parameters.Select(parameter => new ParameterPreview(
                "@" + parameter.Name, parameter.Filled, Preview(SecretText.Redact(parameter.Value, secrets))))],
        };
        // Only outputs with a text form can be empty text: a table source has none, so its "" isn't "sent nothing".
        var advice = StepAdvisor.Advise(
            widget,
            inputTexts,
            [.. outputTexts.Where(output => HasText(outputs[output.Id], output.DataType)).Select(output => (output.Id, output.Text))],
            fromCache ? 0 : elapsed,
            options).ToList();
        advice.AddRange(StepAdvisor.AdviseTables(widget, [.. step.Inputs.Select(input => input.Value)], [.. widget.Outputs
            .Where(port => outputs.ContainsKey(port.Id))
            .Select(port => outputs[port.Id])]));

        // What the widget reported itself (Q7) wins over the engine's advice with the same code.
        var reported = invoked.Reported;
        advice.RemoveAll(issue => reported.Any(own => own.Code == issue.Code));
        advice.AddRange(reported);
        return new WidgetOutcome(RunStatus.Succeeded, null, succeeded, invoked.Outcome.Published, advice);
    }

    // A file output's artifact id, for the run panel's download (DEC-099).
    private static string? FileIdOf(object value) => value is FileLink file ? file.Id : null;

    /// <summary>A pinned widget's step (DEC-091): its outputs are the pins, it reports them as previews, and it didn't run.</summary>
    private StepResult Pinned(AnalyzedWidget widget, RunState state, Dictionary<string, object> pins)
    {
        var secrets = state.References.Secrets;
        var succeeded = new WidgetSucceeded(
            widget.Id,
            [.. widget.Outputs.Where(port => pins.ContainsKey(port.Id))
                .Select(port => new OutputPreview(port.Id, port.DataType, Preview(SecretText.Redact(Text(pins[port.Id], port.DataType), secrets))) { FileId = FileIdOf(pins[port.Id]) })],
            0)
        {
            Why = new StepWhy(StepWhyKind.Pinned),
        };
        return new StepResult(new WidgetOutcome(RunStatus.Succeeded, null, succeeded)) { Outputs = pins };
    }

    private string Text(object value, string dataType) => StepReport.Text(catalog.DataTypes, value, dataType);

    private bool HasText(object value, string dataType) =>
        value is string || catalog.DataTypes.FindConverter(dataType, BuiltInDataTypes.Text.Id) is not null;

    private string Preview(string text) => StepReport.Preview(text, options.MaxPreviewLength);

    private async Task<WidgetOutcome?> CheckRequirementsAsync(AnalyzedWidget widget, CancellationToken cancellationToken)
    {
        if (widget.Descriptor.Requirements.Count == 0 || services.GetService(typeof(IRequirementChecker)) is not IRequirementChecker checker)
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

    /// <summary>What taking a step from the cache or running it gave: the one place a step's facts travel to its result.</summary>
    /// <param name="FromCache">Whether the outputs came from the cache.</param>
    /// <param name="Outcome">The outcome: succeeded with its published results, or failed or cancelled.</param>
    /// <param name="Paused">How long the step waited at its checkpoints, left out of its time.</param>
    /// <param name="Usage">The tokens its model calls reported (DEC-091); <see langword="null"/> from the cache or without calls.</param>
    private sealed record Invocation(bool FromCache, WidgetOutcome Outcome, TimeSpan Paused, ModelUsage? Usage)
    {
        /// <summary>The values on the widget's outputs, by port id.</summary>
        public IReadOnlyDictionary<string, object> Outputs { get; init; } = new Dictionary<string, object>(StringComparer.Ordinal);

        /// <summary>The step's label for the steps after it, or <see langword="null"/> when it leaves none.</summary>
        public Sensitivity? Label { get; init; }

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
