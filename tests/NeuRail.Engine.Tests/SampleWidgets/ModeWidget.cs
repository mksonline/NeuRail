using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Sends the run's mode; it has a draft profile, so drafts and finals cache apart (R3.20).</summary>
[Widget("test.mode", "Mode", "Testing", DraftProfile = "says draft")]
public sealed class ModeWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, context.Run.Mode.ToString());
        return Task.CompletedTask;
    }
}
