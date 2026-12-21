using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Outputs;

/// <summary>Shows the linked text as a result of the run, in the run's output panel.</summary>
[Widget("flowchemy.text-output", "Text Output", "Outputs", Icon = "Output", Keywords = "result, show, display, print",
    Description = "Shows the text as a result of the run.")]
public sealed class TextOutputWidget : WidgetBase
{
    /// <summary>The text to show.</summary>
    [Input("Text")]
    public Input<string> Text { get; } = new();

    /// <summary>The result's title in the output panel, for example <c>Greeting</c>.</summary>
    [Property("Title", Placeholder = "e.g. Greeting")]
    public string? Title { get; set; }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Publish(context.Get(Text), Title);
        return Task.CompletedTask;
    }
}
