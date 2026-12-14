using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Sets a runtime variable from an expression, like Set Variable.</summary>
[Widget("test.remember", "Remember", "Testing")]
public sealed class RememberWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Name")]
    public string Name { get; set; } = "Count";

    [Property("Value", Editor = Editors.Expression)]
    public string Value { get; set; } = string.Empty;

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.SetVariable(Name, Value);
        context.Set(Text, Value);
        return Task.CompletedTask;
    }
}
