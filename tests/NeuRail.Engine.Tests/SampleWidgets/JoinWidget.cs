using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Joins any number of linked texts with " + ", after an optional prefix.</summary>
[Widget("test.join", "Join", "Testing")]
public sealed class JoinWidget : WidgetBase
{
    [Input("Prefix", Required = false)]
    public Input<string> Prefix { get; } = new();

    [Input("Parts", Required = false, Multiple = true)]
    public Input<string> Parts { get; } = new();

    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, context.Get(Prefix) + string.Join(" + ", context.GetAll(Parts)));
        return Task.CompletedTask;
    }
}
