namespace NeuRail.Core.Widgets;

/// <summary>
/// A frame owner that calls the widgets inside its frame one at a time, while its own step runs, such as Lead Agent
/// (R7.10, DEC-145). It has no items: it decides during its lifecycle which member works next, gives it a task and reads
/// the answer, through <see cref="IWidgetContext.Helpers"/>. The task leaves through <see cref="IFrameWidget.ItemOutput"/>,
/// and the answer comes back over the member's own link into <see cref="IFrameWidget.ResultInput"/>.
/// </summary>
/// <remarks>
/// Every member must be an <see cref="IFrameHelperWidget"/>. An implementation only names its two ports: the members of
/// <see cref="IFrameWidget"/> that are about items are never called.
/// </remarks>
public interface ICallingFrameWidget : IFrameWidget
{
    /// <summary>The most helpers one frame may hold.</summary>
    const int MaxHelpers = 20;

    /// <inheritdoc />
    bool IFrameWidget.ContinueWhenItemFails => true;

    /// <inheritdoc />
    IReadOnlyList<object> IFrameWidget.GetItems(IWidgetContext context) => [];

    /// <inheritdoc />
    void IFrameWidget.Collect(IReadOnlyList<FrameItemResult> results)
    {
    }
}
