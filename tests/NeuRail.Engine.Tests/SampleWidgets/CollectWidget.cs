using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Publishes the names of the documents in each value it gets, so tests can see how links were combined.</summary>
[Widget("test.collect", "Collect", "Testing")]
public sealed class CollectWidget : WidgetBase
{
    /// <summary>Document lists from any number of links.</summary>
    [Input("Documents", Multiple = true)]
    public Input<IReadOnlyList<Document>> Documents { get; } = new();

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Publish(string.Join(" | ", context.GetAll(Documents).Select(list => string.Join(",", list.Select(document => document.Name)))));
        return Task.CompletedTask;
    }
}
