using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Gives a two-row table with one empty value; with <see cref="Cited"/>, its cells cite sources, as Extract's do.</summary>
[Widget("test.table", "Table", "Testing")]
public sealed class TableWidget : WidgetBase
{
    [Output("Table")]
    public Output<Table> Table { get; } = new();

    [Property("Cited")]
    public bool Cited { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var line = new Citation(1, string.Empty, "a.md", "Line 1", "Acme 10");
        context.Set(Table, new Table(
            "Contracts",
            [new("document", ColumnType.Text), new("client", ColumnType.Text), new("value", ColumnType.Number), new("empty", ColumnType.Text)],
            [["a.md", "Acme", 10m, null], ["b.md", "Globex", null, null]],
            Cited ? [[null, line, line, null], [null, line, null, null]] : null));
        return Task.CompletedTask;
    }
}
