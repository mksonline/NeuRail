using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;

namespace NeuRail.Widgets.Flow;

/// <summary>
/// Repeats the widgets inside its frame once per item (R2.17, DEC-074). The list comes from one of three inputs: text
/// (one item per line), documents (one per document) or a table (one per row, as <c>column: value</c> lines). Item
/// feeds the frame's first widget, and widgets inside also read the item as <c>{{item}}</c> in text and <c>item</c> in
/// expressions, with <c>{{index}}</c> and <c>index</c> counting from 1. The frame's last widget links back into Result;
/// after the last item, Results is a table with one row per item. The engine runs the frame (<see cref="IFrameWidget"/>);
/// items run one at a time, and a failed item stops the run unless "Continue when an item fails" is on.
/// </summary>
[Widget(TypeId, "For Each", WidgetCategories.Steer, Icon = "Repeat", Keywords = "loop, iterate, repeat, list, items, frame",
    Description = "Repeats the widgets in its frame once per item of a list and collects the results.")]
public sealed class ForEachWidget : WidgetBase, IFrameWidget
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.for-each";

    private IReadOnlyList<FrameItemResult> _results = [];

    /// <summary>A list as text: one item per line; blank lines are skipped.</summary>
    [Input("List", Required = false, Description = "One item per line.")]
    public Input<string> List { get; } = new();

    /// <summary>A list of documents: one item per document, its content.</summary>
    [Input("Documents", Required = false, Description = "One item per document.")]
    public Input<IReadOnlyList<Document>> Documents { get; } = new();

    /// <summary>A table: one item per row.</summary>
    [Input("Rows", Required = false, Description = "One item per row.")]
    public Input<Table> Rows { get; } = new();

    /// <summary>The frame's last widget links here, once per item.</summary>
    [Input("Result", Required = false, Description = "Link the frame's last widget here.")]
    public Input<string> Result { get; } = new();

    /// <summary>The current item, for the frame's first widget.</summary>
    [Output("Item", Description = "The current item, for the first widget inside the frame.")]
    public Output<string> Item { get; } = new();

    /// <summary>After the last item: one row per item with its number, whether it succeeded and its result.</summary>
    [Output("Results", Description = "One row per item: item, ok and result.")]
    public Output<Table> Results { get; } = new();

    /// <summary>Whether the other items still run when one fails.</summary>
    [Property("Continue when an item fails", Description = "Run the other items when one fails; its result stays empty.")]
    public bool ContinueOnFailure { get; set; }

    /// <inheritdoc />
    Port IFrameWidget.ItemOutput => Item;

    /// <inheritdoc />
    Port IFrameWidget.ResultInput => Result;

    /// <inheritdoc />
    bool IFrameWidget.ContinueWhenItemFails => ContinueOnFailure;

    /// <inheritdoc />
    public IReadOnlyList<object> GetItems(IWidgetContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var lists = new List<IReadOnlyList<object>>();
        if (context.Get(List) is { } text)
        {
            lists.Add([.. text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Trim().Length > 0)]);
        }

        if (context.GetAll(Documents) is { Count: > 0 } documents)
        {
            lists.Add([.. documents.SelectMany(list => list).Select(document => document.Content)]);
        }

        if (context.Get(Rows) is { } table)
        {
            // A Confidential column's values stay masked in each item, as they are in the table's text (DEC-079).
            lists.Add([.. table.Rows.Select(row => string.Join('\n', table.Columns.Select((column, i) => $"{column.Name}: {SensitivityHints.CellText(column, row[i])}")))]);
        }

        return lists.Count switch
        {
            1 => lists[0],
            0 => throw new WidgetException("For Each has no list.", "Link a list, documents or a table to it."),
            _ => throw new WidgetException("For Each has more than one list linked.", "Link only one of List, Documents and Rows."),
        };
    }

    /// <inheritdoc />
    public void Collect(IReadOnlyList<FrameItemResult> results) => _results = results ?? throw new ArgumentNullException(nameof(results));

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var rows = _results
            .Select(result => (IReadOnlyList<object?>)[(decimal)(result.Index + 1), result.Status == RunStatus.Succeeded, Text(result.Value)])
            .ToList();
        context.Set(Results, new Table(
            "Results",
            [new TableColumn("item", ColumnType.Number), new TableColumn("ok", ColumnType.YesNo), new TableColumn("result", ColumnType.Text)],
            rows));
        return Task.CompletedTask;
    }

    private static string? Text(object? value) => value switch
    {
        null => null,
        string text => text,
        _ => value.ToString(),
    };
}
