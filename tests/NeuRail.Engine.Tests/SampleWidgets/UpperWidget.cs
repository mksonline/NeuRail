using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Upper-cases one required text.</summary>
[Widget("test.upper", "Upper", "Testing")]
public sealed class UpperWidget : WidgetBase
{
    [Input("Text")]
    public Input<string> Text { get; } = new();

    [Output("Upper")]
    public Output<string> Upper { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Upper, context.Get(Text)!.ToUpperInvariant());
        return Task.CompletedTask;
    }
}
