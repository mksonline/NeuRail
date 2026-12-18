using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Passes its text on, but fails with an expected failure when the text is "bad".</summary>
[Widget("test.reject", "Reject", "Testing")]
public sealed class RejectWidget : WidgetBase
{
    [Input("Text")]
    public Input<string> Text { get; } = new();

    [Output("Text")]
    public Output<string> Passed { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var text = context.Get(Text)!;
        if (text == "bad")
        {
            throw new WidgetException("The text is bad.", "Give it good text.");
        }

        context.Set(Passed, text);
        return Task.CompletedTask;
    }
}
