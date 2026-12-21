using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Leaves its output unset, or sets it to null.</summary>
[Widget("test.quiet", "Quiet", "Testing")]
public sealed class QuietWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Set null")]
    public bool SetNull { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        if (SetNull)
        {
            context.Set(Text, null!);
        }

        return Task.CompletedTask;
    }
}
