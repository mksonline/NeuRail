namespace NeuRail.Core.Widgets;

/// <summary>
/// A widget that can work for the owner of an <see cref="ICallingFrameWidget"/> frame, such as Agent (R7.10, DEC-145):
/// its required input takes the task, and its first output gives the answer.
/// </summary>
/// <remarks>
/// Implementations count everything their model does in <see cref="IWidgetContext.Budget"/> when there is one, and stop
/// when it is used up. What a helper may do is its own setting, never the owner's: the task is all it gets from it.
/// </remarks>
public interface IFrameHelperWidget
{
    /// <summary>What the helper is for, in the words of whoever built the workflow. The owner's model chooses by it.</summary>
    string? Purpose { get; }
}
