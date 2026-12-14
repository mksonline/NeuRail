using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>Throws a cancellation nobody asked for, like an HTTP client timeout.</summary>
[Widget("test.timing-out", "Timing out", "Testing")]
public sealed class TimingOutWidget : WidgetBase
{
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) =>
        throw new TaskCanceledException("The request timed out.");
}
