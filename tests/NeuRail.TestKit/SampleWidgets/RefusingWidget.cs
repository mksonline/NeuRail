using NeuRail.Core.Widgets;

namespace NeuRail.TestKit.SampleWidgets;

/// <summary>
/// A fake widget that fails the expected way: a <see cref="WidgetException"/> with the message "Nope." and the
/// recommendation "Try something else.".
/// </summary>
[Widget("test.refusing", "Refusing", "Testing")]
public sealed class RefusingWidget : WidgetBase
{
    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) =>
        throw new WidgetException("Nope.", "Try something else.");
}
