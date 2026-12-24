using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>A widget that lists tools and names one more (R7.6).</summary>
[Widget("test.tool-list", "Tool List", "Testing")]
public sealed class ToolListWidget : WidgetBase
{
    [Property("Tools")]
    public IReadOnlyList<ToolRef> Tools { get; set; } = [];

    [Property("Last")]
    public ToolRef Last { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
