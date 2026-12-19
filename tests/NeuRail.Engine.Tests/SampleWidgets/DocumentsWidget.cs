using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Sends two documents.</summary>
[Widget("test.documents", "Documents", "Testing")]
public sealed class DocumentsWidget : WidgetBase
{
    [Output("Documents")]
    public Output<IReadOnlyList<Document>> Documents { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Documents, [new Document("a.md", "# A"), new Document("b.txt", "B")]);
        return Task.CompletedTask;
    }
}
