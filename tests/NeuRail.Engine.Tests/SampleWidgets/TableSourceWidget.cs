using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Gives only a table source, as a Data Table linked only through Source does: a value with no text form.</summary>
[Widget("test.table-source", "Table source", "Testing")]
public sealed class TableSourceWidget : WidgetBase
{
    [Output("Source")]
    public Output<TableSource> Source { get; } = new();

    [Property("Ontology")]
    public string? Ontology { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Source, new TableSource("Shop", "Customers", Ontology));
        return Task.CompletedTask;
    }
}
