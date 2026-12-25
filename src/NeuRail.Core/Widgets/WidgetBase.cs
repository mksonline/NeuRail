using System.Diagnostics;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Widgets;

/// <summary>
/// The base class of every widget. Derive from it, declare ports and properties with attributes, and put the
/// behaviour in <see cref="ExecuteCoreAsync"/>. <see cref="RunAsync"/> is the one sealed run lifecycle (R1.47,
/// DEC-044): requirement and property checks, the logging scope, timing, cancellation, error wrapping and cleanup
/// happen there once, for every widget (<c>docs/WIDGET_GUIDE.md</c>).
/// </summary>
/// <remarks>
/// Overriders: keep a public parameterless constructor (the serializer and the catalog create widgets), get services
/// from <see cref="IWidgetContext.Services"/>, pass the cancellation token on, and throw <see cref="WidgetException"/>
/// for expected failures. A widget that holds resources implements <see cref="IAsyncDisposable"/> or
/// <see cref="IDisposable"/>; <see cref="RunAsync"/> disposes it when the run ends, even after a failure.
/// </remarks>
public abstract class WidgetBase
{
    /// <summary>Initializes the widget and gives every port its id.</summary>
    /// <exception cref="InvalidOperationException">The widget class breaks a widget rule; the message says which.</exception>
    protected WidgetBase() => WidgetMetadata.For(GetType()).BindPorts(this);

    /// <summary>
    /// Runs the widget's lifecycle (DEC-044). In order: checks its properties and required inputs; calls
    /// <see cref="ExecuteCoreAsync"/> inside a logging scope; logs how long it took; and disposes the widget when it
    /// holds resources, even after a failure or cancellation. The engine does the parts that need the whole run before
    /// and after this call: it resolves inputs (Combine, converters, shared read-only values), looks up the step cache,
    /// applies the time and output-size quotas and redacts what leaves the server.
    /// </summary>
    /// <param name="context">What the widget can see and do during this run.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>A task that completes when the widget has finished.</returns>
    /// <exception cref="WidgetException">
    /// A check failed, the widget reported an expected failure, or it failed unexpectedly; unexpected failures get a
    /// generic message with a reference, and the details go to the log only.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task RunAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var metadata = WidgetMetadata.For(GetType());
        using var scope = WidgetLog.BeginWidgetScope(context.Logger, metadata.Widget.Id, context.Run.WidgetId);
        var started = Stopwatch.GetTimestamp();
        try
        {
            ThrowIfNotReady(metadata, context);
            // The run events already say when a step started and finished (DEC-079), so the base adds no trace lines.
            await context.WaitAtBreakpointAsync(BreakpointBefore, cancellationToken).ConfigureAwait(false);
            await ExecuteCoreAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsUnexpected(exception, cancellationToken))
        {
            var reference = Guid.NewGuid().ToString("N")[..8];
            WidgetLog.FailedUnexpectedly(context.Logger, exception, metadata.Widget.Id, context.Run.WidgetId, reference);
            throw new WidgetException(
                $"{metadata.Widget.Name} failed unexpectedly (reference: {reference}).",
                "Try again. If it keeps failing, give this reference to whoever runs this NeuRail server.",
                exception);
        }
        finally
        {
            await DisposeAsync(metadata, context).ConfigureAwait(false);
        }

        WidgetLog.Finished(context.Logger, metadata.Widget.Id, context.Run.WidgetId, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    /// <summary>Checks the widget's settings beyond what attributes express; the default finds nothing.</summary>
    /// <returns>Issues to report, for example a template placeholder without a value.</returns>
    public virtual IEnumerable<ValidationIssue> Validate() => [];

    /// <summary>
    /// Whether this step, with its settings of now, acts on something outside the run, such as sending a write to a server
    /// or running a tool (DEC-136). The engine then runs it every time and never takes its result from the step cache,
    /// because skipping the step would skip what it does. The default is <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// Overriders: answer from the properties, whose references are filled in by then (HTTP Request: any method but GET).
    /// A step that only reads or computes leaves it off, so an unchanged step can be reused.
    /// </remarks>
    public virtual bool ActsOutsideRun => false;

    /// <summary>The breakpoint every widget has (DEC-070): the run waits there before the widget's own work.</summary>
    public const string BreakpointBefore = "before";

    /// <summary>
    /// Adds a line to the run's trace (DEC-070, spec §5.8), such as the sources chosen or the query run. Details must
    /// not hold secrets or Confidential values: mask them first; the engine also redacts the run's secrets.
    /// </summary>
    /// <param name="context">The run context.</param>
    /// <param name="kind">What the entry tells.</param>
    /// <param name="message">One line.</param>
    /// <param name="details">Named details, or <see langword="null"/>.</param>
    protected static void Trace(IWidgetContext context, TraceKind kind, string message, IReadOnlyDictionary<string, string>? details = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.RaiseTrace(TraceEntry.Create(kind, message, details));
    }

    /// <summary>
    /// Marks an inner checkpoint, such as "before the query" (DEC-070): a breakpoint set under <paramref name="name"/>
    /// pauses a watched run here (DEC-081); without one it goes on at once.
    /// </summary>
    /// <param name="context">The run context.</param>
    /// <param name="name">The checkpoint's name: letters, digits and dashes.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the run may go on.</returns>
    protected static ValueTask CheckpointAsync(IWidgetContext context, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.WaitAtBreakpointAsync(name, cancellationToken);
    }

    /// <summary>Does the widget's work: read inputs, write outputs, publish results.</summary>
    /// <param name="context">What the widget can see and do during this run.</param>
    /// <param name="cancellationToken">Cancels the run; pass it to every asynchronous call.</param>
    /// <returns>A task that completes when the work is done.</returns>
    protected abstract Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken);

    // Cleanup must not hide the run's own outcome, so a failing Dispose is logged and swallowed.
    private async Task DisposeAsync(WidgetMetadata metadata, IWidgetContext context)
    {
        try
        {
            if (this is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            else if (this is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
        catch (Exception exception)
        {
            WidgetLog.CleanupFailed(context.Logger, exception, metadata.Widget.Id, context.Run.WidgetId);
        }
    }

    private static bool IsUnexpected(Exception exception, CancellationToken cancellationToken) =>
        exception is not WidgetException && !(exception is OperationCanceledException && cancellationToken.IsCancellationRequested);

    private void ThrowIfNotReady(WidgetMetadata metadata, IWidgetContext context)
    {
        var error = WidgetValidator.Validate(this).FirstOrDefault(issue => issue.Severity == IssueSeverity.Error);
        if (error is not null)
        {
            var failure = new WidgetException(error.Message, error.Recommendation) { Code = error.Code };
            // For the engine, which reports the property with the failure (R7.12, DEC-149).
            failure.Data[nameof(WidgetFailed.Property)] = error.Path is null ? null : IssueTarget.PropertyOf(error.Path);
            throw failure;
        }

        var missing = metadata.Inputs.FirstOrDefault(input => input.Required && !input.HasValue(this, context));
        if (missing is not null)
        {
            throw new WidgetException($"The input \"{missing.Label}\" has no value.", "Link an upstream widget to it.") { Code = IssueCodes.RequiredInputNotLinked };
        }
    }
}
