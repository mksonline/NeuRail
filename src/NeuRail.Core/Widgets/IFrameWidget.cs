using NeuRail.Core.Runs;

namespace NeuRail.Core.Widgets;

/// <summary>
/// A widget that owns a frame (DEC-074): the engine runs the widgets inside the frame once per item the owner gives,
/// then hands the owner every item's result. The engine knows frames, not For Each, so another owner (Parallel, On
/// Error) can reuse it. The owner sits outside its frame. Its <see cref="ItemOutput"/> feeds the frame's first widget,
/// and the frame's last widget links back into its <see cref="ResultInput"/>; the engine treats that link as the loop's
/// return, not as a cycle.
/// </summary>
/// <remarks>
/// Order in a run: <see cref="GetItems"/> reads the owner's inputs (never <see cref="ResultInput"/>), the frame runs once
/// per item, <see cref="Collect"/> receives the results, and then the owner runs its sealed lifecycle
/// (<see cref="WidgetBase.RunAsync"/>), where <see cref="WidgetBase"/>'s <c>ExecuteCoreAsync</c> sets its outputs from
/// what it collected. Implementations keep the collected results only on the instance, which belongs to one run.
/// </remarks>
public interface IFrameWidget
{
    /// <summary>The output that carries the current item to the widgets inside the frame.</summary>
    Port ItemOutput { get; }

    /// <summary>The input the frame's last widget links back into; it never counts as a link into the owner from outside.</summary>
    Port ResultInput { get; }

    /// <summary>Whether the other items still run when one fails; otherwise the first failure fails the owner.</summary>
    bool ContinueWhenItemFails { get; }

    /// <summary>Gives the items to run the frame for, read from the owner's inputs.</summary>
    /// <param name="context">The owner's context; <see cref="ResultInput"/> has no value yet.</param>
    /// <returns>The items, in order; each is a value of <see cref="ItemOutput"/>'s data type.</returns>
    /// <exception cref="WidgetException">The inputs can't be turned into items.</exception>
    IReadOnlyList<object> GetItems(IWidgetContext context);

    /// <summary>Takes every item's result before the owner's lifecycle runs.</summary>
    /// <param name="results">One result per item, in item order.</param>
    void Collect(IReadOnlyList<FrameItemResult> results);
}

/// <summary>The result of one item of a frame.</summary>
/// <param name="Index">The item's position, from 0.</param>
/// <param name="Item">The item.</param>
/// <param name="Status">Whether every widget of the item ran (or was not taken), or one failed.</param>
/// <param name="Value">The value linked into the owner's result input, or <see langword="null"/> when the item failed or gave none.</param>
public sealed record FrameItemResult(int Index, object Item, RunStatus Status, object? Value);
