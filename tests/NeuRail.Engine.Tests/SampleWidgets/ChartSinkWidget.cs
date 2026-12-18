using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Publishes a bar chart whose title, label, series name and SVG all carry its text, so redaction shows.</summary>
[Widget("test.chart", "Chart", "Testing")]
public sealed class ChartSinkWidget : WidgetBase
{
    [Input("Text")]
    public Input<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var text = context.Get(Text) ?? string.Empty;
        var spec = new ChartSpec(ChartKind.Bar, text, text, text, [text], [new ChartSeries(text, [1m])]);
        context.Publish(new Chart(spec, $"<svg><title>{text}</title></svg>"));
        return Task.CompletedTask;
    }
}
