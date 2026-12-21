using NeuRail.Core.Widgets;
using Microsoft.Extensions.Time.Testing;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Moves the test clock on by <see cref="Seconds"/>, as if it took that long, then sends "done".</summary>
[Widget("test.slow", "Slow", "Testing")]
public sealed class SlowWidget : WidgetBase
{
    /// <summary>The text it sends.</summary>
    [Output("Text")]
    public Output<string> Text { get; } = new();

    /// <summary>How long it pretends to take.</summary>
    [Property("Seconds")]
    public int Seconds { get; set; }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        ((FakeTimeProvider)context.Services.GetService(typeof(TimeProvider))!).Advance(TimeSpan.FromSeconds(Seconds));
        context.Set(Text, "done");
        return Task.CompletedTask;
    }
}
