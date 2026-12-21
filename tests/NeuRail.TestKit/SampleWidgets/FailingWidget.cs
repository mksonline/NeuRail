using NeuRail.Core.Widgets;

namespace NeuRail.TestKit.SampleWidgets;

/// <summary>
/// A fake widget that fails unexpectedly with an <see cref="InvalidOperationException"/> whose message is an internal
/// detail, for testing that hosts show the generic message and keep the details in the log.
/// </summary>
[Widget("test.failing", "Failing", "Testing")]
public sealed class FailingWidget : WidgetBase
{
    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Boom: internal detail.");
}
