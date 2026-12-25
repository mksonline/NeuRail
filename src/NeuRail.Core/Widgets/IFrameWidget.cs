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
public sealed record FrameItemResult(int Index, object Item, RunStatus Status, object? Value)
{
    /// <summary>The model tokens the item's widgets used (DEC-091), summed; <see langword="null"/> when none reported any.</summary>
    public ModelUsage? Usage { get; init; }

    /// <summary>Why the item failed, from the step that failed first, with what to do about it; <see langword="null"/> when it didn't.</summary>
    public string? Problem { get; init; }
}

/// <summary>
/// A frame owner that repeats its frame round after round until it says stop (R3.2, DEC-094), such as Repeat Until.
/// <see cref="IFrameWidget.GetItems"/> gives the first round's item (one item); after each round the engine calls
/// <see cref="AfterRoundAsync"/>, which stops the frame or gives the next round's item. The engine never runs more than
/// <see cref="MaxRounds"/> rounds (it asks after the last one too, and ignores a decision to go on), nor more than a
/// frame's item caps allow, and a failed round fails the owner as a failed
/// item does unless <see cref="IFrameWidget.ContinueWhenItemFails"/>.
/// </summary>
/// <remarks>
/// <see cref="MaxRounds"/> is read after <see cref="IFrameWidget.GetItems"/>, so an implementation may set it from its
/// properties and the run's mode there (a draft runs one round). <see cref="AfterRoundAsync"/> gets the owner's context:
/// it may call models, keep artifacts and raise trace entries, but it sets no outputs (its lifecycle does, after
/// <see cref="IFrameWidget.Collect"/>).
/// </remarks>
public interface IRepeatFrameWidget : IFrameWidget
{
    /// <summary>The most rounds the frame runs, at least 1.</summary>
    int MaxRounds { get; }

    /// <summary>Decides, after a round, whether the frame runs again.</summary>
    /// <param name="context">The owner's context.</param>
    /// <param name="rounds">Every round so far, the last one last.</param>
    /// <param name="cancellationToken">Cancels the decision.</param>
    /// <returns>Stop, or the next round's item.</returns>
    /// <exception cref="WidgetException">The decision can't be made; the owner fails.</exception>
    Task<RoundDecision> AfterRoundAsync(IWidgetContext context, IReadOnlyList<FrameItemResult> rounds, CancellationToken cancellationToken);
}

/// <summary>What an <see cref="IRepeatFrameWidget"/> decided after a round.</summary>
/// <param name="Stop">Whether the frame stops here.</param>
/// <param name="NextItem">The next round's item when it goes on; a value of the item output's data type.</param>
public sealed record RoundDecision(bool Stop, object? NextItem = null)
{
    /// <summary>Stops the frame.</summary>
    public static RoundDecision Done { get; } = new(true);
}
