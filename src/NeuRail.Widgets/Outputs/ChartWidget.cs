using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Outputs;

/// <summary>
/// Turns a table into a chart (R2.13, Q6): a spec with the chart's data and an SVG drawing built from escaped text
/// only, which the output panel shows as an image. The x axis is a text or date column, the series are number columns;
/// left empty, both are picked from the table, and so is the kind.
/// </summary>
[Widget(TypeId, "Chart", "Outputs", Icon = "BarChart",
    Description = "Draws a table as a line, bar, stacked bar, scatter or pie chart, shown in the output panel.")]
public sealed class ChartWidget : WidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.chart";

    /// <summary>The table to draw.</summary>
    [Input("Table", Description = "The rows to draw, such as Calculate's result.")]
    public Input<Table> Table { get; } = new();

    /// <summary>The question the chart answers; its title when Title is empty.</summary>
    [Input("Question", Required = false, Description = "The question the chart answers: it becomes the title when Title is empty.")]
    public Input<string> Question { get; } = new();

    /// <summary>The chart: its spec and its SVG.</summary>
    [Output("Chart", Description = "The chart's spec and its SVG drawing.")]
    public Output<Chart> Chart { get; } = new();

    /// <summary>The kind of chart.</summary>
    [Property("Kind", Description = "Auto picks a line over dates, bars over text, and a scatter of two number columns.")]
    public ChartKind Kind { get; set; } = ChartKind.Auto;

    /// <summary>The title.</summary>
    [Property("Title", Placeholder = "e.g. Remaining value by client")]
    public string? Title { get; set; }

    /// <summary>The column along the x axis.</summary>
    [Property("X column", Placeholder = "e.g. client", Description = "The labels (a text or date column), or the x values of a scatter (a number column). Empty: the first that fits.")]
    public string? X { get; set; }

    /// <summary>The number columns to draw, separated by commas.</summary>
    [Property("Value columns", Placeholder = "e.g. Remaining, Billed", Description = "Number columns separated by commas, one series each (a pie draws the first). Empty: every number column.")]
    public string? Values { get; set; }

    /// <inheritdoc />
    public override IEnumerable<ValidationIssue> Validate()
    {
        if (Columns(Values).Count > ChartSpec.MaxSeries)
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, $"A chart draws at most {ChartSpec.MaxSeries} value columns.", "Keep the most important ones, or draw two charts.")
                .AtPath("values");
        }

        if (Title is { Length: > 200 })
        {
            yield return ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "Keep the title to 200 characters.", "Shorten the title.").AtPath("title");
        }
    }

    /// <inheritdoc />
    protected override Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        var table = context.Get(Table) ?? throw new WidgetException("Chart got no table.", "Link a table, such as Calculate's result.");
        var title = (!string.IsNullOrWhiteSpace(Title) ? Title : context.Get(Question))?.Trim() ?? string.Empty;
        var spec = ChartData.Build(table, Kind, X, Columns(Values), title.Length > 200 ? title[..200] : title);
        var chart = new Chart(spec, ChartSvg.Draw(spec));
        context.Set(Chart, chart);
        context.Publish(chart, spec.Title.Length > 0 ? spec.Title : null);
        return Task.CompletedTask;
    }

    private static List<string> Columns(string? list) =>
        [.. (list ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
