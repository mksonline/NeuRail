using Microsoft.Extensions.DependencyInjection;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Gives a table of one amount, and what it was read from, as set.</summary>
[Widget("test.amount", "Amount", "Testing")]
public sealed class AmountWidget : WidgetBase
{
    [Output("Table")]
    public Output<Table> Table { get; } = new();

    [Output("Source")]
    public Output<TableSource> Source { get; } = new();

    [Property("Amount")]
    public int Amount { get; set; }

    [Property("Label")]
    public Sensitivity Label { get; set; }

    [Property("Note")]
    public string? Note { get; set; }

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        context.Set(Table, new Table("Invoices", [new("amount", ColumnType.Number) { Sensitivity = Label }], [[(decimal)Amount]]));
        context.Set(Source, new TableSource("Shop", "Invoices") { Floor = Label });
        return Task.CompletedTask;
    }
}

/// <summary>Says a table's first cell with its label, and a source's floor.</summary>
[Widget("test.amount-reader", "Amount reader", "Testing")]
public sealed class AmountReaderWidget : WidgetBase
{
    [Input("Table", Required = false)]
    public Input<Table> Table { get; } = new();

    [Input("Source", Required = false)]
    public Input<TableSource> Source { get; } = new();

    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var said = context.Get(Table) is { } table ? $"{Core.Data.Table.CellText(table.Rows[0][0])} {table.Columns[0].Sensitivity}" : $"floor {context.Get(Source)?.Floor}";
        context.Set(Text, said);
        return Task.CompletedTask;
    }
}

/// <summary>Reads a file of a store as a table through the table source, as Data Table does, and says how many rows it has.</summary>
[Widget("test.file-table", "File table", "Testing")]
public sealed class FileTableWidget : WidgetBase
{
    [Property("Path")]
    public string Path { get; set; } = "a.txt";

    [Output("Text")]
    public Output<string> Text { get; } = new();

    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var table = await context.Services.GetRequiredService<IDataTableSource>().ReadAsync(new DataTableQuery { Store = "Docs", Path = Path }, cancellationToken);
        context.Set(Text, $"{table.Rows.Count} rows");
    }
}
