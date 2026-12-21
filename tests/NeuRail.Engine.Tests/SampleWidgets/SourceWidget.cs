using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Sends a fixed text.</summary>
[Widget("test.source", "Source", "Testing")]
public sealed class SourceWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Value", Required = true)]
    public string Value { get; set; } = "Hi";

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, Value);
        return Task.CompletedTask;
    }
}
