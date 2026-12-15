using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Gives Knowledge without a store property, so its own step may be cached.</summary>
[Widget("test.knowledge", "Knowledge", "Testing")]
public sealed class KnowledgeWidget : WidgetBase
{
    [Output("Knowledge")]
    public Output<Knowledge> Knowledge { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Knowledge, new Knowledge("Docs", string.Empty, []));
        return Task.CompletedTask;
    }
}

/// <summary>Reads Knowledge, like Chat: the index behind it can change between runs, so it's never cached.</summary>
[Widget("test.ask", "Ask", "Testing")]
public sealed class AskWidget : WidgetBase
{
    [Input("Knowledge")]
    public Input<Knowledge> Knowledge { get; } = new();

    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, context.Get(Knowledge)!.Store);
        return Task.CompletedTask;
    }
}

/// <summary>Sets each of its outputs only when it's linked, as Data Source does with Documents.</summary>
[Widget("test.two-outputs", "Two Outputs", "Testing")]
public sealed class TwoOutputsWidget : WidgetBase
{
    [Output("First")]
    public Output<string> First { get; } = new();

    [Output("Second")]
    public Output<string> Second { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        foreach (var port in new[] { First, Second }.Where(context.IsLinked))
        {
            context.Set(port, port.Id);
        }

        return Task.CompletedTask;
    }
}
