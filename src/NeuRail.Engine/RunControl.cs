using System.Text.Json.Nodes;
using NeuRail.Core.Runs;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine;

/// <summary>
/// Pauses one run at its breakpoints and lets one controller step it (DEC-081, R3.1). Pass it in
/// <see cref="RunOptions.Control"/>; a run without one never pauses. When the run reaches a breakpoint set on a widget
/// (<see cref="WidgetBase.BreakpointBefore"/> or a checkpoint's name), it reports <see cref="RunPaused"/> and waits
/// until <see cref="StepOver"/>, <see cref="StepInto"/>, <see cref="Continue()"/> or <see cref="Stop"/>, then reports
/// <see cref="RunResumed"/>. A pause longer than the limit stops the run. Thread-safe: the run waits on one thread while
/// a request on another steps it.
/// <para>
/// It also carries the questions of widgets that ask before they act (R7.7, DEC-141). A question waits apart from a
/// breakpoint: only <see cref="Answer"/> with its id answers it, stepping and continuing don't touch it, and a question
/// nobody answers within the limit is a no, after which the run goes on.
/// </para>
/// <para>
/// A run can also be asked to wait while it runs, with <see cref="Pause"/>: it then waits at the next place it can,
/// whether or not it stops at breakpoints, and is stepped and continued like a run that reached a breakpoint.
/// </para>
/// </summary>
public sealed class RunControl : IDisposable
{
    private readonly Lock _lock = new();
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _stopping = new();
    private ResumeKind _mode = ResumeKind.Continue;
    private TaskCompletionSource<ResumeKind>? _waiter;
    private Func<JsonObject, IReadOnlyList<ValidationIssue>>? _editCheck;
    private JsonObject? _edits;
    private TaskCompletionSource<ApprovalAnswer>? _answer;
    private bool _nobodyAnswered;
    private bool _pauseAsked;
    private bool _ended;

    /// <summary>Creates a control for one run.</summary>
    /// <param name="timeProvider">The clock for the pause limit.</param>
    /// <param name="pauseLimit">How long the run may wait at one breakpoint before it is stopped.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pauseLimit"/> isn't positive.</exception>
    public RunControl(TimeProvider timeProvider, TimeSpan pauseLimit)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(pauseLimit, TimeSpan.Zero);
        _time = timeProvider;
        PauseLimit = pauseLimit;
    }

    /// <summary>How long the run may wait at one breakpoint before it is stopped.</summary>
    public TimeSpan PauseLimit { get; }

    /// <summary>
    /// Whether the run pauses at breakpoints; on by default. Off for a run that only needs somebody to ask, so its
    /// breakpoints do nothing and its steps are reused as in a run without a control.
    /// </summary>
    public bool StopsAtBreakpoints { get; init; } = true;

    /// <summary>
    /// Whether somebody answers this run's questions (R7.7); on by default. Off for a run that has a control only so it
    /// can be paused and stopped: a widget that asks then hears at once that there is nobody to ask, as in a run without
    /// a control.
    /// </summary>
    public bool AnswersQuestions { get; init; } = true;

    /// <summary>The question the run waits on now (R7.7), or <see langword="null"/>.</summary>
    public ApprovalRequested? Asking { get; private set; }

    /// <summary>Where the run waits now, or <see langword="null"/> while it runs.</summary>
    public RunPaused? Paused { get; private set; }

    /// <summary>Whether the run was stopped because nobody answered a pause within <see cref="PauseLimit"/>.</summary>
    public bool TimedOut { get; private set; }

    /// <summary>Cancelled when the run is stopped, by <see cref="Stop"/> or the pause limit; the runner links it to the run's token.</summary>
    public CancellationToken Stopping => _stopping.Token;

    /// <summary>
    /// Whether a question of this run went unanswered for the whole limit and nobody has stepped or continued it since.
    /// Later questions are then a no at once, so a loop over many items can't wait the limit out for each.
    /// </summary>
    internal bool NobodyAnswers
    {
        get
        {
            lock (_lock)
            {
                return _nobodyAnswered;
            }
        }
    }

    /// <summary>Whether the next widget should run even when its step is cached, so a step into reaches its checkpoints.</summary>
    internal bool SteppingInto
    {
        get
        {
            lock (_lock)
            {
                return _mode == ResumeKind.StepInto;
            }
        }
    }

    /// <summary>
    /// Asks a run that runs to wait at the next place it can: before its next widget, or at the next checkpoint of the
    /// widget that runs. The step under way isn't cut short. The run then reports <see cref="RunPaused"/> and waits like
    /// one that reached a breakpoint, also when <see cref="StopsAtBreakpoints"/> is off.
    /// </summary>
    /// <returns><see langword="true"/> when the run will wait; <see langword="false"/> when it already waits or has ended.</returns>
    public bool Pause()
    {
        lock (_lock)
        {
            if (_ended || _waiter is not null)
            {
                return false;
            }

            _pauseAsked = true;
            return true;
        }
    }

    /// <summary>Runs the paused widget and pauses before the next one, or at a breakpoint inside it.</summary>
    /// <returns><see langword="true"/> when the run was paused and goes on; <see langword="false"/> when it wasn't waiting.</returns>
    public bool StepOver() => Resume(ResumeKind.StepOver);

    /// <summary>Pauses at the next checkpoint inside the paused widget, or before the next widget.</summary>
    /// <returns><see langword="true"/> when the run was paused and goes on; <see langword="false"/> when it wasn't waiting.</returns>
    public bool StepInto() => Resume(ResumeKind.StepInto);

    /// <summary>Runs on to the next breakpoint.</summary>
    /// <returns><see langword="true"/> when the run was paused and goes on; <see langword="false"/> when it wasn't waiting.</returns>
    public bool Continue() => Resume(ResumeKind.Continue);

    /// <summary>
    /// <i>Continue with my edits</i> (DEC-091): runs on with new properties for the widget the run is paused before. They
    /// get the checks a save gives them; if any fails, the run stays paused. Only a pause before a widget takes edits,
    /// not a checkpoint inside one.
    /// </summary>
    /// <param name="properties">The paused widget's whole new properties.</param>
    /// <param name="errors">Why the properties were refused; empty when they were taken or the run wasn't waiting.</param>
    /// <param name="at">The pause the properties were checked for; a run that has moved on to another pause refuses them. Null skips this.</param>
    /// <returns>
    /// <see langword="true"/> when the run goes on with them; <see langword="false"/> when they were refused (see
    /// <paramref name="errors"/>) or the run isn't paused before a widget.
    /// </returns>
    public bool Continue(JsonObject properties, out IReadOnlyList<ValidationIssue> errors, RunPaused? at = null)
    {
        ArgumentNullException.ThrowIfNull(properties);
        errors = [];
        Func<JsonObject, IReadOnlyList<ValidationIssue>>? check;
        lock (_lock)
        {
            if (_waiter is null || _ended || _editCheck is null || (at is not null && !ReferenceEquals(Paused, at)))
            {
                return false;
            }

            check = _editCheck;
        }

        // Outside the lock: the check creates and binds a widget.
        var found = check(properties);
        if (found.Count > 0)
        {
            errors = found;
            return false;
        }

        lock (_lock)
        {
            // The pause may have ended while the check ran.
            if (_waiter is null || _ended || !ReferenceEquals(_editCheck, check) || (at is not null && !ReferenceEquals(Paused, at)))
            {
                return false;
            }

            _edits = properties;
            _mode = ResumeKind.Continue;
            return _waiter.TrySetResult(ResumeKind.Continue);
        }
    }

    /// <summary>The properties a <see cref="Continue(JsonObject, out IReadOnlyList{ValidationIssue}, RunPaused?)"/> gave, once; then <see langword="null"/>.</summary>
    /// <returns>The edits, or <see langword="null"/> when the run went on without any.</returns>
    internal JsonObject? TakeEdits()
    {
        lock (_lock)
        {
            var edits = _edits;
            _edits = null;
            return edits;
        }
    }

    /// <summary>Answers the question the run waits on (R7.7). An answer counts for that one question.</summary>
    /// <param name="questionId">The question's id, from <see cref="Asking"/>; an id of another question answers nothing.</param>
    /// <param name="allow">Whether the widget may do it.</param>
    /// <returns><see langword="true"/> when the answer was taken; <see langword="false"/> when the run doesn't wait on this question.</returns>
    public bool Answer(string questionId, bool allow)
    {
        lock (_lock)
        {
            return _answer is not null && !_ended && string.Equals(Asking?.Id, questionId, StringComparison.Ordinal)
                && _answer.TrySetResult(allow ? ApprovalAnswer.Allowed : ApprovalAnswer.Refused);
        }
    }

    /// <summary>Asks and waits until the question is answered, the pause limit passes (a no) or the run is stopped.</summary>
    /// <param name="question">The question.</param>
    /// <param name="cancellationToken">Cancels the wait, for example when the run is stopped or the page is closed.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="OperationCanceledException">The run was stopped, or <paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="InvalidOperationException">The run already waits on a question.</exception>
    internal async Task<ApprovalAnswer> AskAsync(ApprovalRequested question, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<ApprovalAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (_answer is not null)
            {
                throw new InvalidOperationException("The run already waits for an answer.");
            }

            if (_ended)
            {
                throw new OperationCanceledException(_stopping.Token);
            }

            _answer = answer;
            Asking = question;
        }

        using var limit = _time.CreateTimer(_ => answer.TrySetResult(ApprovalAnswer.TimedOut), null, PauseLimit, Timeout.InfiniteTimeSpan);
        try
        {
            var given = await answer.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

            // A yes that comes together with a stop is no yes.
            _stopping.Token.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            lock (_lock)
            {
                _nobodyAnswered = given == ApprovalAnswer.TimedOut;
            }

            return given;
        }
        finally
        {
            lock (_lock)
            {
                _answer = null;
                Asking = null;
            }
        }
    }

    /// <summary>Stops the run, paused or not; it ends cancelled. Stopping twice does nothing more.</summary>
    public void Stop() => End(ResumeKind.Stop, waiter: null);

    /// <summary>Whether the run pauses at this breakpoint, given how it was last resumed.</summary>
    /// <param name="breakpoint">The breakpoint's name.</param>
    /// <param name="isSet">Whether the widget has a breakpoint under that name.</param>
    /// <returns><see langword="true"/> to pause.</returns>
    internal bool ShouldPause(string breakpoint, bool isSet)
    {
        lock (_lock)
        {
            if (_pauseAsked)
            {
                // Asked for once: the wait that follows answers it.
                _pauseAsked = false;
                return true;
            }

            // Stepping is only reached from a pause, at a breakpoint or one asked for; breakpoints count only when
            // the run stops at them.
            return _mode switch
            {
                ResumeKind.StepInto => true,
                ResumeKind.StepOver => (StopsAtBreakpoints && isSet) || breakpoint == WidgetBase.BreakpointBefore,
                _ => StopsAtBreakpoints && isSet,
            };
        }
    }

    /// <summary>Waits until the run is stepped, continued or stopped, or the pause limit passes.</summary>
    /// <param name="pause">Where the run waits.</param>
    /// <param name="cancellationToken">Cancels the wait, for example when the page is closed.</param>
    /// <param name="editCheck">
    /// At a pause before a widget, checks properties given with <i>Continue with my edits</i> and returns their errors;
    /// <see langword="null"/> where edits aren't taken.
    /// </param>
    /// <returns>What ended the pause.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="InvalidOperationException">The run already waits.</exception>
    internal async Task<ResumeKind> WaitAsync(RunPaused pause, CancellationToken cancellationToken, Func<JsonObject, IReadOnlyList<ValidationIssue>>? editCheck = null)
    {
        var waiter = new TaskCompletionSource<ResumeKind>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (_waiter is not null)
            {
                throw new InvalidOperationException("The run already waits at a breakpoint.");
            }

            if (_ended)
            {
                return TimedOut ? ResumeKind.TimedOut : ResumeKind.Stop;
            }

            _waiter = waiter;
            _editCheck = editCheck;
            _edits = null;
            Paused = pause;
        }

        using var limit = _time.CreateTimer(_ => End(ResumeKind.TimedOut, waiter), null, PauseLimit, Timeout.InfiniteTimeSpan);
        try
        {
            return await waiter.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (Ended is { } how)
        {
            // Stopping cancels the run's token before it ends the wait, so the wait may see the token first.
            return how;
        }
        finally
        {
            lock (_lock)
            {
                _waiter = null;
                _editCheck = null;
                Paused = null;
            }
        }
    }

    // How the run was ended, or null while it may go on.
    private ResumeKind? Ended
    {
        get
        {
            lock (_lock)
            {
                return !_ended ? null : TimedOut ? ResumeKind.TimedOut : ResumeKind.Stop;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _stopping.Dispose();

    private bool Resume(ResumeKind how)
    {
        lock (_lock)
        {
            if (_waiter is null || _ended)
            {
                return false;
            }

            _mode = how;
            _nobodyAnswered = false;
            return _waiter.TrySetResult(how);
        }
    }

    // Ends the run; the pause limit passes its own wait, so a timer that fires after that wait ended does nothing.
    private void End(ResumeKind how, TaskCompletionSource<ResumeKind>? waiter)
    {
        TaskCompletionSource<ResumeKind>? waiting;
        TaskCompletionSource<ApprovalAnswer>? asking;
        lock (_lock)
        {
            if (_ended || (waiter is not null && !ReferenceEquals(_waiter, waiter)))
            {
                return;
            }

            _ended = true;
            TimedOut = how == ResumeKind.TimedOut;
            waiting = _waiter;
            asking = _answer;
        }

        // Outside the lock, since cancelling runs the run's callbacks; and before the wait ends, so the widget sees its
        // token cancelled and its stop counts as a cancellation, not a failure.
        try
        {
            _stopping.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run has ended and disposed its control.
        }

        waiting?.TrySetResult(how);
        asking?.TrySetCanceled(CancellationToken.None);
    }

    /// <summary>The failure reported for the widget a run waited at when the pause limit stopped it (owner decision Q2).</summary>
    /// <param name="widgetId">The widget.</param>
    /// <returns>The event.</returns>
    internal WidgetFailed TimedOutFailure(string widgetId)
    {
        var limit = PauseLimit.TotalMinutes >= 1
            ? $"{PauseLimit.TotalMinutes:0.#} minute{(PauseLimit.TotalMinutes == 1 ? string.Empty : "s")}"
            : $"{PauseLimit.TotalSeconds:0} seconds";
        return new WidgetFailed(
            widgetId,
            $"The run waited at a breakpoint for {limit} and was stopped.",
            "Run it again and step, continue or stop within that time, or turn off Stop at breakpoints.")
        {
            Code = IssueCodes.WidgetFailure,
        };
    }
}
