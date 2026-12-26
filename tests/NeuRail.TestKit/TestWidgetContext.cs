using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.TestKit;

/// <summary>An <see cref="IWidgetContext"/> for tests: inputs are set directly, and outputs and published results are kept.</summary>
/// <param name="services">The services widgets can use.</param>
/// <param name="logger">The logger widgets write to.</param>
/// <param name="run">The run identity widgets see.</param>
public sealed class TestWidgetContext(IServiceProvider services, ILogger logger, RunInfo run) : IWidgetContext
{
    private readonly Dictionary<string, List<object?>> _inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<KeyValuePair<string, object?>>> _named = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _outputs = new(StringComparer.Ordinal);
    private readonly List<PublishedResult> _published = [];
    private readonly List<string> _order = [];

    /// <inheritdoc />
    public IServiceProvider Services { get; } = services;

    /// <inheritdoc />
    public ILogger Logger { get; } = logger;

    /// <summary>The run identity widgets see; set it with <c>with { Mode = RunMode.Draft }</c> to test a draft (R3.20).</summary>
    public RunInfo Run { get; set; } = run;

    /// <summary>The results published so far, in order.</summary>
    public IReadOnlyList<PublishedResult> Published => _published;

    /// <summary>Adds a value to an input, as if an upstream widget were linked to it.</summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">The input port.</param>
    /// <param name="value">The value.</param>
    public void AddInput<T>(Input<T> port, T value)
    {
        ArgumentNullException.ThrowIfNull(port);
        if (!_inputs.TryGetValue(port.Id, out var values))
        {
            values = [];
            _inputs.Add(port.Id, values);
        }

        values.Add(value);
        _order.Add(port.Id);
    }

    /// <summary>
    /// Adds a value to a named input ("+ input"), as if an upstream widget were linked to it under that name. The value
    /// is also one of the input's values, as in a run.
    /// </summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">The input port.</param>
    /// <param name="name">The named input.</param>
    /// <param name="value">The value.</param>
    public void AddInput<T>(Input<T> port, string name, T value)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        AddInput(port, value);
        if (!_named.TryGetValue(port.Id, out var values))
        {
            values = [];
            _named.Add(port.Id, values);
        }

        values.Add(KeyValuePair.Create(name, (object?)value));
    }

    /// <summary>Gets the value a widget set on an output.</summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">The output port.</param>
    /// <param name="value">The value, when one was set.</param>
    /// <returns><see langword="true"/> when the widget set the output.</returns>
    public bool TryGetOutput<T>(Output<T> port, out T? value)
    {
        ArgumentNullException.ThrowIfNull(port);
        if (_outputs.TryGetValue(port.Id, out var stored))
        {
            value = (T?)stored;
            return true;
        }

        value = default;
        return false;
    }

    /// <inheritdoc />
    public T? Get<T>(Input<T> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return _inputs.TryGetValue(port.Id, out var values) ? (T?)values[0] : default;
    }

    /// <inheritdoc />
    public IReadOnlyList<T> GetAll<T>(Input<T> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return _inputs.TryGetValue(port.Id, out var values) ? [.. values.Cast<T>()] : [];
    }

    /// <inheritdoc />
    /// <remarks>Values added under the same name come back as separate entries; a run joins them.</remarks>
    public IReadOnlyList<KeyValuePair<string, T>> GetNamed<T>(Input<T> port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return _named.TryGetValue(port.Id, out var values) ? [.. values.Select(pair => KeyValuePair.Create(pair.Key, (T)pair.Value!))] : [];
    }

    /// <inheritdoc />
    public void Set<T>(Output<T> port, T value)
    {
        ArgumentNullException.ThrowIfNull(port);
        _outputs[port.Id] = value;
    }

    /// <inheritdoc />
    public void Publish<T>(T value, string? title = null) => _published.Add(new PublishedResult(value, title));

    /// <summary>The runtime variables the widget set, by name, as a run would hold them.</summary>
    public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public void SetVariable(string name, string value) => Variables[name] = value;

    /// <summary>The outputs that follow a variable (R9.10) the widget set, by the variable's name.</summary>
    public Dictionary<string, string> VariableOutputs { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public void SetVariableOutput(string name, string value) => VariableOutputs[name] = value;

    /// <summary>The trace entries the widget raised (DEC-070), in order.</summary>
    public List<TraceEntry> Traces { get; } = [];

    /// <summary>The breakpoints the widget passed, in order: <c>before</c> and its checkpoints.</summary>
    public List<string> Checkpoints { get; } = [];

    /// <inheritdoc />
    public void RaiseTrace(TraceEntry entry) => Traces.Add(entry);

    /// <summary>The widget's artifact store (DEC-092); keeps nothing unless a test sets one, such as a <see cref="MemoryArtifactStore"/>.</summary>
    public IArtifactStore Artifacts { get; set; } = ArtifactStore.None;

    /// <summary>The step's label as the engine would give it (DEC-099); unknown unless a test sets one.</summary>
    public Sensitivity? Sensitivity { get; set; }

    /// <summary>The widgets in the widget's own frame (DEC-145); none unless a test sets them.</summary>
    public IFrameHelpers? Helpers { get; set; }

    /// <summary>The budget the step shares with the widget that called it (DEC-145); none unless a test sets one.</summary>
    public CallBudget? Budget { get; set; }

    /// <summary>The run-time issues the widget reported (DEC-092), in order.</summary>
    public List<ValidationIssue> Reported { get; } = [];

    /// <inheritdoc />
    public void ReportIssue(ValidationIssue issue) => Reported.Add(issue);

    /// <inheritdoc />
    public ValueTask WaitAtBreakpointAsync(string name, CancellationToken cancellationToken)
    {
        Checkpoints.Add(name);
        return ValueTask.CompletedTask;
    }

    /// <summary>Answers what the widget asks before it acts (R7.7); unless a test sets it, there is nobody to ask, as in a run nobody watches.</summary>
    public Func<ApprovalRequest, ApprovalAnswer> OnApproval { get; set; } = _ => ApprovalAnswer.NobodyToAsk;

    /// <summary>What the widget asked, in order.</summary>
    public List<ApprovalRequest> Asked { get; } = [];

    /// <summary>The calls the widget's model made, as they were reported (R7.8): each once when it starts and once when it ends.</summary>
    public List<ToolCallEntry> ToolCalls { get; } = [];

    /// <inheritdoc />
    public ValueTask<ApprovalAnswer> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Asked.Add(request);
        return ValueTask.FromResult(OnApproval(request));
    }

    /// <inheritdoc />
    public void ReportToolCall(ToolCallEntry call) => ToolCalls.Add(call);

    /// <summary>The inputs in the order their values were added, as the link order (R3.3).</summary>
    /// <param name="ports">The inputs to order.</param>
    /// <returns>Port ids, one per added value.</returns>
    public IReadOnlyList<string> LinkOrder(IEnumerable<Port> ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        var ids = ports.Select(port => port.Id).ToHashSet(StringComparer.Ordinal);
        return [.. _order.Where(ids.Contains)];
    }

    /// <summary>The ids of the outputs that count as linked, or <see langword="null"/> (the default) for all of them.</summary>
    public ISet<string>? LinkedOutputs { get; set; }

    /// <inheritdoc />
    public bool IsLinked(Port port)
    {
        ArgumentNullException.ThrowIfNull(port);
        return LinkedOutputs?.Contains(port.Id) ?? true;
    }
}
