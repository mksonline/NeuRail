using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Lists tools, as an agent does, and never finishes on its own.</summary>
[Widget("test.waiting-tools", "Waiting Tools", "Testing")]
public sealed class WaitingToolsWidget : WidgetBase
{
    [Property("Tools")]
    public IReadOnlyList<ToolRef> Tools { get; set; } = [];

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);
}
