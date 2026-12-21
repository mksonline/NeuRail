using NeuRail.Core.Data;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests.SampleWidgets;

/// <summary>Adds a column "double" of twice the "value" column, empty where it is empty, as a Calculate formula does.</summary>
[Widget("test.double", "Double", "Testing")]
public sealed class DoubleWidget : WidgetBase
{
    [Input("Table")]
    public Input<Table> Table { get; } = new();

    [Output("Table")]
    public Output<Table> Result { get; } = new();

    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var table = context.Get(Table)!;
        var value = table.IndexOf("value");
        context.Set(Result, new Table(
            "Doubled",
            [.. table.Columns, new("double", ColumnType.Number)],
            [.. table.Rows.Select(row => (IReadOnlyList<object?>)[.. row, row[value] is decimal number ? number * 2 : null])]));
        return Task.CompletedTask;
    }
}
