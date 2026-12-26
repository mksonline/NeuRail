using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using Microsoft.Extensions.Logging;

namespace NeuRail.Core.Widgets;

/// <summary>What a running widget can see and do: read inputs, write outputs, publish results and use services.</summary>
public interface IWidgetContext
{
    /// <summary>Services for widgets, such as <c>IChatClientProvider</c> and <c>IFileStore</c>.</summary>
    IServiceProvider Services { get; }

    /// <summary>The logger for this widget run. Log ids and counts, never secrets, prompts or document contents.</summary>
    ILogger Logger { get; }

    /// <summary>Which run, workspace and widget instance this is.</summary>
    RunInfo Run { get; }

    /// <summary>Gets the first value of an input, after the input's Combine setting (R1.48) has combined its links.</summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">The input port.</param>
    /// <returns>The first linked value, or <see langword="default"/> when nothing is linked.</returns>
    T? Get<T>(Input<T> port);

    /// <summary>
    /// Gets every value of an input that allows several links, combined as the input's Combine setting says: a list
    /// in link order by default; one joined value for concatenate; one value per name for merge by name; and list
    /// items paired up by position for zip.
    /// </summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">The input port.</param>
    /// <returns>The values, in link order; empty when nothing is linked.</returns>
    IReadOnlyList<T> GetAll<T>(Input<T> port);

    /// <summary>
    /// Gets the values linked to an input through named inputs ("+ input" on the card, R1.48), by name. Values that
    /// share a name are joined into one; plain links without a name aren't included.
    /// </summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">The input port.</param>
    /// <returns>The named values, in the order the names were first linked; empty when the context has no names.</returns>
    IReadOnlyList<KeyValuePair<string, T>> GetNamed<T>(Input<T> port) => [];

    /// <summary>
    /// Sets a runtime variable for the rest of the run (R1.38): widgets that run later read it as <c>$var:Name</c>, and it
    /// hides a static variable of the same name until the run ends. Contexts outside the engine don't support it.
    /// </summary>
    /// <param name="name">The variable's name (<see cref="References.ReferenceNames"/>).</param>
    /// <param name="value">The value, as text.</param>
    /// <exception cref="NotSupportedException">This context doesn't keep runtime variables.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> isn't a valid variable name.</exception>
    void SetVariable(string name, string value) => throw new NotSupportedException("This context doesn't keep runtime variables.");

    /// <summary>Sets a runtime variable of a type: one of <see cref="Variables.VariableType.LongText"/> may be longer (R9.11).</summary>
    /// <param name="name">The variable's name.</param>
    /// <param name="value">Its value.</param>
    /// <param name="type">Its type.</param>
    /// <exception cref="WidgetException">The value is too long for the type, or holds a reference.</exception>
    void SetVariable(string name, string value, Variables.VariableType type) => SetVariable(name, value);

    /// <summary>
    /// Sets the output that follows a variable of the widget (<see cref="WidgetAttribute.VariableOutputs"/>, R9.10). A
    /// variable that has no output of its own is passed over.
    /// </summary>
    /// <param name="name">The variable's name.</param>
    /// <param name="value">Its value.</param>
    void SetVariableOutput(string name, string value) => throw new NotSupportedException("This context has no outputs that follow a variable.");

    /// <summary>
    /// Whether an output of this widget is linked to another widget in the run (R2.3), so a widget can skip work only
    /// an unlinked output needs, as Data Source skips loading files when only its Knowledge is linked. A context that
    /// can't tell, like one written before this member, says every output is linked, so the widget does all its work.
    /// </summary>
    /// <param name="port">One of this widget's outputs.</param>
    /// <returns><see langword="true"/> when the output is linked, or when the context can't tell.</returns>
    bool IsLinked(Port port) => true;

    /// <summary>
    /// The order of the widget's incoming links on some of its inputs (R3.3, DEC-094): one port id per link that brought a
    /// value, in the order the links were made. A widget that reads several inputs as one sequence, such as Document
    /// Writer, walks <see cref="GetAll{T}"/> of each port in this order. Empty when the host doesn't know the order; the
    /// widget then takes the ports in their declared order.
    /// </summary>
    /// <param name="ports">The inputs to order.</param>
    /// <returns>Port ids in link order, one per link with a value.</returns>
    IReadOnlyList<string> LinkOrder(IEnumerable<Port> ports) => [];

    /// <summary>Sets the value of an output for the widgets downstream.</summary>
    /// <typeparam name="T">The port's value type.</typeparam>
    /// <param name="port">The output port.</param>
    /// <param name="value">The value to send.</param>
    void Set<T>(Output<T> port, T value);

    /// <summary>Publishes a result to show in the run's output panel.</summary>
    /// <typeparam name="T">The result's type; its data type picks the output viewer.</typeparam>
    /// <param name="value">The result.</param>
    /// <param name="title">An optional title for the result.</param>
    void Publish<T>(T value, string? title = null);

    /// <summary>
    /// Sends a trace entry (DEC-070): the engine reports it as a <c>TraceRaised</c> run event, capped per run. The
    /// default keeps nothing, so other contexts need no change. Widgets call <c>WidgetBase.Trace</c> instead.
    /// </summary>
    /// <param name="entry">The entry.</param>
    void RaiseTrace(TraceEntry entry)
    {
    }

    /// <summary>
    /// Waits at a breakpoint when one is set on this widget under <paramref name="name"/> (DEC-070): <c>before</c> or a
    /// checkpoint's name. The default completes at once; the engine's context pauses here when the run has a control
    /// (DEC-081) and throws <see cref="OperationCanceledException"/> when the run is stopped while waiting.
    /// </summary>
    /// <param name="name">The breakpoint's name.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the run may go on.</returns>
    ValueTask WaitAtBreakpointAsync(string name, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <summary>
    /// Asks the person who started the run whether the widget may do one thing (R7.7), and waits for the answer. It has
    /// nothing to do with breakpoints: it asks with or without them, and stepping or continuing is never a yes. Waiting
    /// doesn't use the widget's time. Go on only with <see cref="ApprovalAnswer.Allowed"/>, only once, and only with
    /// exactly the inputs that were shown. A run somebody watches has somebody to ask when a widget in it lists tools for
    /// its model (<see cref="Editors.Tools"/>) or when it stops at breakpoints. Any other run, and a context written before
    /// this member, always says no.
    /// </summary>
    /// <param name="request">What the widget wants to do, with every value whole.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The answer; anything but <see cref="ApprovalAnswer.Allowed"/> is a no.</returns>
    /// <exception cref="OperationCanceledException">The run was stopped while it waited.</exception>
    ValueTask<ApprovalAnswer> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken) => new(ApprovalAnswer.NobodyToAsk);

    /// <summary>
    /// Tells the terminal that the widget's model called a tool (R7.8): once when the call starts and once when it ends,
    /// with the same id. The engine reports it live, cut, redacted, and masked when the step's data is Confidential. The
    /// default keeps nothing.
    /// </summary>
    /// <param name="call">The call.</param>
    void ReportToolCall(ToolCallEntry call)
    {
    }

    /// <summary>
    /// The widget's artifact store (DEC-092): scoped to the project, workflow and widget that define the work and to the
    /// run. Look an artifact up by its key before doing the work, and keep what you made, so a later run (or session)
    /// reuses it. The default keeps nothing, so other contexts need no change.
    /// </summary>
    IArtifactStore Artifacts => ArtifactStore.None;

    /// <summary>
    /// Reports a run-time issue about this step (Q7, DEC-092), such as values a model couldn't find: the engine raises
    /// it as an <c>IssueRaised</c> run event, shown in the Issues tab and the terminal, and replays it when the step is
    /// reused from the cache. Use a warning or information; throw a <see cref="WidgetException"/> to fail the step. The
    /// default keeps nothing.
    /// </summary>
    /// <param name="issue">The issue. Its message names what it is about, never a secret or a document's text.</param>
    void ReportIssue(ValidationIssue issue)
    {
    }

    /// <summary>
    /// The highest label of what reached this step so far (DEC-099, M13.4b): the labels of the document stores it read or
    /// listed, and of the steps linked into it. It only rises during the step, so read it after the reads it should
    /// cover. <see langword="null"/> when nothing labelled reached the step; what unknown means is the widget's call. The
    /// engine also raises every artifact the step keeps to at least this label. The default is unknown.
    /// </summary>
    Sensitivity? Sensitivity => null;

    /// <summary>
    /// The widgets inside this widget's frame, to call one at a time while its step runs (R7.10, DEC-145), when the widget
    /// is an <see cref="ICallingFrameWidget"/>; otherwise, and in contexts without frames, <see langword="null"/>.
    /// </summary>
    IFrameHelpers? Helpers => null;

    /// <summary>
    /// The budget this step shares with the widget that called it (R7.10, DEC-145): an <see cref="IFrameHelperWidget"/>
    /// counts everything its model does in it. <see langword="null"/> for a widget that works on its own.
    /// </summary>
    CallBudget? Budget => null;
}
