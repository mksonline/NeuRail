using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Publishes the documents linked to it, without a title.</summary>
[Widget("test.documents-sink", "Documents Sink", "Testing")]
public sealed class DocumentsSinkWidget : WidgetBase
{
    [Input("Documents")]
    public Input<IReadOnlyList<Document>> Documents { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Publish(context.Get(Documents));
        return Task.CompletedTask;
    }
}
