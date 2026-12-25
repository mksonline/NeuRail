namespace NeuRail.Core.Widgets;

/// <summary>
/// The widgets inside the frame of an <see cref="ICallingFrameWidget"/>, for its owner to call while its step runs
/// (R7.10, DEC-145). A call is a real step of that widget: with its own settings, tools, approvals, time and place in the
/// terminal. The owner's own time stands still meanwhile.
/// </summary>
public interface IFrameHelpers
{
    /// <summary>The helpers, in workflow order.</summary>
    IReadOnlyList<FrameHelper> All { get; }

    /// <summary>Gives a helper a task and waits for its answer. One at a time.</summary>
    /// <param name="helperId">The helper's <see cref="FrameHelper.Id"/>.</param>
    /// <param name="task">The task, as text. References in it aren't filled in.</param>
    /// <param name="budget">What the helper may use, together with everybody else who counts in it.</param>
    /// <param name="cancellationToken">Cancels the call before it starts; a run that is stopped ends it at any time.</param>
    /// <returns>The answer, or why there is none (<see cref="FrameItemResult.Problem"/>).</returns>
    /// <exception cref="ArgumentException">The frame holds no such helper.</exception>
    /// <exception cref="InvalidOperationException">Another call is still running, or the owner's step has ended.</exception>
    /// <exception cref="WidgetException">The run can't start another step.</exception>
    /// <exception cref="OperationCanceledException">The run was stopped.</exception>
    Task<FrameItemResult> AskAsync(string helperId, string task, CallBudget budget, CancellationToken cancellationToken);
}

/// <summary>A widget the owner of an <see cref="ICallingFrameWidget"/> frame can call.</summary>
/// <param name="Id">The widget's id.</param>
/// <param name="Label">Its label, or its type's name. It may come from an imported file.</param>
/// <param name="Purpose">What it is for (<see cref="IFrameHelperWidget.Purpose"/>).</param>
public sealed record FrameHelper(string Id, string Label, string? Purpose)
{
    /// <summary>Whether it lists tools, so that it needs steps of its own to find something out.</summary>
    public bool HasTools { get; init; }
}
