using NeuRail.Core.Widgets;

namespace NeuRail.TestKit.SampleWidgets;

/// <summary>A fake widget that waits until its run is cancelled, for testing cancellation and timeouts.</summary>
[Widget("test.waiting", "Waiting", "Testing")]
public sealed class WaitingWidget : WidgetBase
{
    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) =>
        Task.Delay(Timeout.Infinite, cancellationToken);
}
