using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.SampleWidgets;

/// <summary>The WIDGET_GUIDE's smallest example, under a test type id.</summary>
[Widget("test.text-source", "Text Source", "Inputs", Icon = "TextFields", Description = "Provides a fixed piece of text.")]
public sealed class TextSourceWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Text", Editor = Editors.MultilineText, Required = true)]
    public string Value { get; set; } = "World";

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, Value);
        return Task.CompletedTask;
    }
}
