using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Takes a Hub, as an output widget does (DEC-173), and says whose it is. It can wait, to meet its time limit.</summary>
[Widget("test.hub-taker", "Hub Taker", "Testing")]
public sealed class HubTakerWidget : WidgetBase
{
    [Input("Hub", Required = false)]
    public Input<HubValue> Hub { get; } = new();

    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Wait")]
    public bool Wait { get; set; }

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        if (Wait)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        context.Set(Text, context.Get(Hub)?.Agent ?? "nobody");
    }
}
