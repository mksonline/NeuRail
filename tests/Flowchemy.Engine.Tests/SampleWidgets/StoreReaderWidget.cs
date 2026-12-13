using Flowchemy.Core.Widgets;

namespace Flowchemy.Engine.Tests.SampleWidgets;

/// <summary>A widget with a store property, whose results must never come from the step cache.</summary>
[Widget("test.store-reader", "Store Reader", "Testing")]
public sealed class StoreReaderWidget : WidgetBase
{
    [Output("Text")]
    public Output<string> Text { get; } = new();

    [Property("Store", Editor = Editors.Store)]
    public string Store { get; set; } = string.Empty;

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Text, Store);
        return Task.CompletedTask;
    }
}
