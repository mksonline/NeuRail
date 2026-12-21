using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>A widget with a plan stage (a draft profile) that needs a component to render, for the plan-preview rule.</summary>
[Widget("test.planner", "Planner", "Testing", DraftProfile = "Plans only")]
[Requires("gpu", Purpose = "Renders.")]
public sealed class PlannerWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, context.Run.Mode.ToString());
        return Task.CompletedTask;
    }
}
