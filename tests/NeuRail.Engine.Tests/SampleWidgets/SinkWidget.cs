using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Publishes its required text with the title "Result".</summary>
[Widget("test.sink", "Sink", "Testing")]
public sealed class SinkWidget : WidgetBase
{
    [Input("Text")]
    public Input<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Publish(context.Get(Text), "Result");
        return Task.CompletedTask;
    }
}
