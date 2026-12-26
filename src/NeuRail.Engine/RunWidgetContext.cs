using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Security;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine;

/// <summary>
/// The <see cref="IWidgetContext"/> of one widget in a run. Inputs come from the outputs of upstream widgets, in link
/// order, converted when the ports' data types differ and combined as each input's Combine setting says (R1.48); a
/// missing or <see langword="null"/> output counts as no value. A step's outputs are kept in <see cref="Written"/>
/// until the step ends (AR-F23); the runner then shares them read-only with every widget downstream (fan-out). Each
/// must fit the output-size quota.
/// </summary>
/// <param name="widget">The widget being run.</param>
/// <param name="state">The run: its outputs so far, services, references, live events and control.</param>
/// <param name="dataTypes">The data types, to label published results and measure outputs.</param>
/// <param name="logger">The host's logger for the widget's type; the widget gets it behind a <see cref="WidgetLogger"/>.</param>
/// <param name="run">The run, workspace and widget ids.</param>
/// <param name="maxOutputCharacters">The output-size quota.</param>
/// <param name="maxPreviewLength">The most characters of one value a reported call shows.</param>
internal sealed class RunWidgetContext(
    AnalyzedWidget widget,
    RunState state,
    DataTypeRegistry dataTypes,
    ILogger logger,
    RunInfo run,
    int maxOutputCharacters,
    int maxPreviewLength) : IWidgetContext
{
    private readonly List<ResultPublished> _published = [];
    private readonly List<ValidationIssue> _reported = [];
    private readonly Dictionary<(string WidgetId, string PortId), object> _outputs = state.Outputs;
    private readonly RunReferences _references = state.References;

    /// <summary>
    /// The step's inputs as they were when it was prepared, in link order, before Combine; <see langword="null"/> for a
    /// frame owner's context before its step, which reads the run's outputs as they are.
    /// </summary>
    public IReadOnlyList<(ResolvedLink Link, object Value)>? Given { get; init; }

    /// <summary>
    /// What the step set, by port id, until the runner takes it (<see cref="RunState.Take"/>); <see langword="null"/>
    /// for a frame owner's context before its step, which writes into the run's outputs.
    /// </summary>
    public Dictionary<string, object>? Written { get; init; }

    /// <summary>The tokens this step's model calls report (DEC-091).</summary>
    public UsageCounter Usage { get; } = new();

    /// <summary>What the step read and wrote outside the run (DEC-092), for the read-aware step cache.</summary>
    public StepReads Reads { get; } = new();

    /// <summary>The artifacts the step used (DEC-092).</summary>
    public StepArtifacts ArtifactUses { get; } = new();

    /// <summary>The node whose artifacts the step keeps, or <see langword="null"/> when the run keeps none.</summary>
    public ArtifactScope? Scope { get; init; }

    /// <summary>Whether the step rebuilds what it keeps instead of reusing it (DEC-107): reuse is off, or it is the target of Run this step.</summary>
    public bool Refresh { get; init; }

    /// <summary>The host's artifact workspace, or <see langword="null"/> when it has none.</summary>
    public IArtifactWorkspace? ArtifactWorkspace { get; init; }

    /// <summary>The highest label of the steps linked into this one (DEC-099), or <see langword="null"/>.</summary>
    public Core.Data.Sensitivity? Upstream { get; init; }

    /// <inheritdoc />
    public Core.Data.Sensitivity? Sensitivity => Labels.Max(Upstream, Reads.Label);

    /// <summary>The host's source fingerprints, or <see langword="null"/> when it keeps none.</summary>
    public ISourceFingerprints? Fingerprints { get; init; }

    /// <summary>The host's source tags, or <see langword="null"/> when it keeps none.</summary>
    public ISourceTags? SourceTags { get; init; }

    /// <summary>The helpers in the widget's own frame, while its step runs (DEC-145).</summary>
    public FrameCalls? Calls { get; set; }

    /// <inheritdoc />
    IFrameHelpers? IWidgetContext.Helpers => Calls;

    /// <inheritdoc />
    public CallBudget? Budget { get; init; }

    /// <summary>The issues the widget reported (Q7), in order.</summary>
    public IReadOnlyList<ValidationIssue> Reported => _reported;

    /// <inheritdoc />
    public IServiceProvider Services => field ??= new StepServices(state.Services, Usage, Reads, Fingerprints, SourceTags, state.WorkspaceId);

    /// <inheritdoc />
    public IArtifactStore Artifacts => field ??= Scope is { } scope && ArtifactWorkspace is { } workspace
        ? new ScopedArtifactStore(workspace, scope, ArtifactUses, state.ArtifactBudget, () => Sensitivity, Refresh)
        : ArtifactStore.None;

    /// <inheritdoc />
    public ILogger Logger => field ??= new WidgetLogger(logger, () => _references.Secrets, Run);

    /// <inheritdoc />
    public RunInfo Run { get; } = run;

    /// <summary>The results the widget published, in order, with text redacted.</summary>
    public IReadOnlyList<ResultPublished> Published => _published;

    /// <summary>The widget's time quota, which stops while the run waits at a checkpoint; <see langword="null"/> outside a step.</summary>
    public StepTimeout? Timeout { get; init; }

    /// <inheritdoc />
    public void RaiseTrace(TraceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // Created again, so the limits hold whoever built the entry, then the run's secrets are redacted; the run
        // reports it live and caps the entries per run (DEC-070, DEC-081).
        string Mask(string text) => SecretText.Redact(text, _references.Secrets);
        var limited = TraceEntry.Create(entry.Kind, entry.Message, entry.Details);
        state.Trace(widget.Id, limited with
        {
            Message = Mask(limited.Message),
            Details = limited.Details?.ToDictionary(pair => pair.Key, pair => Mask(pair.Value), StringComparer.Ordinal),
        });
    }

    /// <inheritdoc />
    /// <remarks>Named after the widget, with the run's secrets redacted and without a target or a fix, at most <see cref="MaxReportedIssues"/> per step; the runner raises them after the step (DEC-092).</remarks>
    public void ReportIssue(ValidationIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        string Mask(string text) => SecretText.Redact(text, _references.Secrets);
        // Named after the widget, like the engine's own advice, so the Issues tab reads the same for both.
        var message = issue.Message.StartsWith(widget.Label + ":", StringComparison.Ordinal) ? issue.Message : $"{widget.Label}: {issue.Message}";
        var masked = issue with
        {
            // A code built from data never carries a secret on (DEC-118): it reads as a plain widget failure.
            Code = FailureText.Code(issue.Code, _references.Secrets),
            Message = Mask(message),
            Recommendation = issue.Recommendation is null ? null : Mask(issue.Recommendation),

            // A step speaks for its own widget, and what it read must not come back as a button (DEC-148).
            Target = null,
            Fix = null,
        };
        lock (_reported)
        {
            if (_reported.Count < MaxReportedIssues)
            {
                _reported.Add(masked);
            }
        }
    }

    /// <summary>The most issues one step may report.</summary>
    public const int MaxReportedIssues = 20;

    /// <inheritdoc />
    /// <remarks>
    /// The runner itself waits at <see cref="WidgetBase.BreakpointBefore"/> before each widget (also for cached steps and
    /// frame owners), so here only checkpoints count. While the run waits, the widget's time quota stops (DEC-081).
    /// </remarks>
    /// <exception cref="OperationCanceledException">The run was stopped while it waited, or <paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask WaitAtBreakpointAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (state.Control is not { } control
            || name == WidgetBase.BreakpointBefore
            || !control.ShouldPause(name, widget.Node.Breakpoints?.Contains(name, StringComparer.Ordinal) == true))
        {
            return;
        }

        var pause = new RunPaused(widget.Id, name) { Item = state.ItemIndex };
        Timeout?.Pause();
        ResumeKind how;
        try
        {
            // The wait starts before the event goes out, so a step sent the moment the browser sees it finds the run waiting.
            var waiting = control.WaitAsync(pause, cancellationToken);
            state.Live?.TryWrite(pause);
            how = await waiting.ConfigureAwait(false);
        }
        finally
        {
            Timeout?.Resume();
        }

        state.Live?.TryWrite(new RunResumed(widget.Id, how));
        if (how is ResumeKind.Stop or ResumeKind.TimedOut)
        {
            if (how == ResumeKind.TimedOut)
            {
                state.Live?.TryWrite(control.TimedOutFailure(widget.Id));
            }

            throw new OperationCanceledException(control.Stopping);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The question goes out whole, only on the run's live stream, which only the person who started the run reads. What
    /// can't be shown as it is, because it holds or looks like a secret, is refused: a yes must never cover something hidden.
    /// </remarks>
    public async ValueTask<ApprovalAnswer> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (state.Control is not { AnswersQuestions: true } control || state.Live is not { } live)
        {
            return ApprovalAnswer.NobodyToAsk;
        }

        if (control.NobodyAnswers)
        {
            return ApprovalAnswer.TimedOut;
        }

        if (request.Inputs.Any(input => Hides(input.Key) || Hides(input.Value)) || Hides(request.Name))
        {
            return ApprovalAnswer.NotShowable;
        }

        // The values are copied, so what is shown can't change under the question.
        var question = new ApprovalRequested(widget.Id, Guid.NewGuid().ToString("N"), request.Name, new Dictionary<string, string>(request.Inputs, StringComparer.Ordinal))
        {
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : SecretText.Redact(request.Description, _references.Secrets),
            OnlyReads = request.OnlyReads,
            MayUseNetwork = request.MayUseNetwork,
            Item = state.ItemIndex,
        };
        Timeout?.Pause();
        ApprovalAnswer answer;
        try
        {
            // The wait starts before the event goes out, so an answer sent the moment the browser sees it finds the run waiting.
            var waiting = control.AskAsync(question, cancellationToken);
            live.TryWrite(question);
            answer = await waiting.ConfigureAwait(false);
        }
        finally
        {
            Timeout?.Resume();
        }

        live.TryWrite(new ApprovalAnswered(widget.Id, question.Id, answer));
        return answer;

        bool Hides(string text) => !string.Equals(SecretText.Redact(text, _references.Secrets), text, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Not counted with the trace's entries: a widget that traces a lot must not hide what a model did. A widget's own
    /// budget bounds its calls; past <see cref="MaxToolCallReports"/> in one step the rest is left out, with one warning.
    /// </remarks>
    public void ReportToolCall(ToolCallEntry call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var count = Interlocked.Increment(ref _toolCallReports);
        if (count > MaxToolCallReports)
        {
            if (count == MaxToolCallReports + 1)
            {
                RaiseTrace(TraceEntry.Create(TraceKind.Warning, "This step made more tool calls than are shown; the rest is left out here."));
            }

            return;
        }

        var confidential = Sensitivity == Core.Data.Sensitivity.Confidential;
        string Shown(string text) => confidential && text.Length > 0 ? SensitivityHints.Mask : StepReport.Preview(SecretText.Redact(text, _references.Secrets), maxPreviewLength);
        state.Live?.TryWrite(new ToolCallReported(widget.Id, call with
        {
            Tool = StepReport.Preview(SecretText.Redact(call.Tool, _references.Secrets), MaxToolNameLength),
            Inputs = call.Inputs.ToDictionary(input => input.Key, input => Shown(input.Value), StringComparer.Ordinal),
            Result = call.Result is null ? null : Shown(call.Result),
        }));
    }

    private const int MaxToolNameLength = 100;

    /// <summary>The most tool-call events of one step: a start and an end for five times the calls an Agent may make.</summary>
    internal const int MaxToolCallReports = 500;

    private int _toolCallReports;

    /// <summary>The values the widget receives, in link order, each with the link it came through, before Combine.</summary>
    /// <param name="widget">The widget.</param>
    /// <param name="outputs">The run's outputs so far.</param>
    /// <returns>The linked values that are present.</returns>
    public static List<(ResolvedLink Link, object Value)> Inputs(AnalyzedWidget widget, Dictionary<(string WidgetId, string PortId), object> outputs)
    {
        var values = new List<(ResolvedLink, object)>();
        foreach (var link in widget.Incoming)
        {
            if (outputs.TryGetValue((link.From.Id, link.FromPort.Id), out var value))
            {
                values.Add((link, link.Converter is null ? value : link.Converter.Convert(value)));
            }
        }

        return values;
    }

    /// <inheritdoc />
    /// <remarks>An output someone asked to see as a result (R9.4) counts too: the widget must make it.</remarks>
    public bool IsLinked(Port port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return widget.Outgoing.Any(link => link.FromPort.Id == port.Id) || widget.Shown.Any(shown => shown.Asked && shown.Port.Id == port.Id);
    }

    /// <inheritdoc />
    public T? Get<T>(Input<T> port)
    {
        var values = GetAll(port);
        return values.Count > 0 ? values[0] : default;
    }

    /// <inheritdoc />
    public IReadOnlyList<T> GetAll<T>(Input<T> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        var linked = Linked(port.Id);
        if (linked.Count == 0)
        {
            return [];
        }

        var values = linked.Select(item => item.Value).ToList();
        IReadOnlyList<object> combined = widget.InputSettings(port.Id).Combine switch
        {
            InputCombine.Concatenate => [ValueCombiner.Join(typeof(T), values)],
            InputCombine.MergeByName => [.. linked
                .GroupBy(item => item.Name ?? string.Empty, StringComparer.Ordinal)
                .SelectMany(group => group.Key.Length == 0
                    ? group.Select(item => item.Value)
                    : [ValueCombiner.Join(typeof(T), [.. group.Select(item => item.Value)])])],
            InputCombine.Zip => ValueCombiner.Zip(typeof(T), values),
            _ => values,
        };
        return [.. combined.Cast<T>()];
    }

    /// <inheritdoc />
    public IReadOnlyList<KeyValuePair<string, T>> GetNamed<T>(Input<T> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return [.. Linked(port.Id)
            .Where(item => item.Name is not null)
            .GroupBy(item => item.Name!, StringComparer.Ordinal)
            .Select(group => KeyValuePair.Create(group.Key, (T)ValueCombiner.Join(typeof(T), [.. group.Select(item => item.Value)])))];
    }

    /// <inheritdoc />
    /// <exception cref="WidgetException">The value is larger than the output-size quota.</exception>
    public void Set<T>(Output<T> port, T value)
    {
        ArgumentNullException.ThrowIfNull(port);
        SetOutput(port.Id, value);
    }

    /// <inheritdoc />
    /// <exception cref="WidgetException">The value is larger than the output-size quota.</exception>
    public void SetVariableOutput(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (widget.Descriptor.OutputIdOf(name) is { } id
            && widget.Outputs.FirstOrDefault(port => port.Id == id) is { } port && string.Equals(port.Label, name, StringComparison.Ordinal))
        {
            SetOutput(id, value);
        }
    }

    private void SetOutput<T>(string portId, T value)
    {
        if (value is null)
        {
            if (Written is { } unset)
            {
                unset.Remove(portId);
            }
            else
            {
                _outputs.Remove((widget.Id, portId));
            }

            return;
        }

        if (Size(value) is var size && size > maxOutputCharacters)
        {
            throw new WidgetException(
                $"{widget.Label} produced {size:N0} characters on \"{portId}\", but a step may send at most {maxOutputCharacters:N0}.",
                "Give it a smaller input, or ask an administrator to raise the limit on a widget's output.");
        }

        if (Written is { } written)
        {
            written[portId] = value;
        }
        else
        {
            _outputs[(widget.Id, portId)] = value;
        }
    }

    /// <inheritdoc/>
    public void SetVariable(string name, string value) => _references.SetVariable(name, value);

    /// <inheritdoc />
    public void SetVariable(string name, string value, Core.Variables.VariableType type) => _references.SetVariable(name, value, type);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> has no registered data type.</exception>
    public void Publish<T>(T value, string? title = null)
    {
        var dataType = dataTypes.Find(typeof(T))
            ?? throw new InvalidOperationException($"A {typeof(T).Name} can't be published: it has no registered data type.");
        object? shown = value switch
        {
            string text => SecretText.Redact(text, _references.Secrets),
            Chart chart => Redacted(chart),
            _ => value,
        };
        _published.Add(new ResultPublished(widget.Id, title, dataType.Id, shown));
    }

    // A chart's labels and title come from data and the run's text, so a secret in them is masked like any published text.
    private Chart Redacted(Chart chart)
    {
        string Mask(string text) => SecretText.Redact(text, _references.Secrets);
        var spec = chart.Spec with
        {
            Title = Mask(chart.Spec.Title),
            XLabel = Mask(chart.Spec.XLabel),
            YLabel = Mask(chart.Spec.YLabel),
            Labels = [.. chart.Spec.Labels.Select(Mask)],
            Series = [.. chart.Spec.Series.Select(series => series with { Name = Mask(series.Name) })],
        };
        return new Chart(spec, Mask(chart.Svg));
    }

    /// <inheritdoc />
    /// <remarks>The order of the workflow's links into the widget, as <see cref="Inputs"/> reads them.</remarks>
    public IReadOnlyList<string> LinkOrder(IEnumerable<Port> ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        var ids = ports.Select(port => port.Id).ToHashSet(StringComparer.Ordinal);
        return [.. Linked().Where(item => ids.Contains(item.Link.ToPort.Id)).Select(item => item.Link.ToPort.Id)];
    }

    private List<(string? Name, object Value)> Linked(string portId) =>
        [.. Linked().Where(item => item.Link.ToPort.Id == portId).Select(item => (item.Link.Name, item.Value))];

    private IReadOnlyList<(ResolvedLink Link, object Value)> Linked() => Given ?? Inputs(widget, _outputs);

    // The length of the value as text: a table's cells as their text, a chart's drawing; other values aren't measured yet.
    private static long Size(object value) => value switch
    {
        string text => text.Length,
        IEnumerable<Document> documents => documents.Sum(document => (long)document.Content.Length),
        Table table => table.Columns.Sum(column => (long)column.Name.Length) + table.Rows.Sum(row => row.Sum(cell => (long)Table.CellText(cell).Length)),
        Chart chart => chart.Svg.Length,
        _ => 0,
    };
}
