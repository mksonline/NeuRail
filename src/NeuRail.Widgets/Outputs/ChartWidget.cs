using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.Widgets.Models;
using NeuRail.Widgets.Shared;

namespace NeuRail.Widgets.Outputs;

/// <summary>
/// Turns a table into a chart (R2.13, Q6): a spec with the chart's data and an SVG drawing built from escaped text
/// only, which the output panel shows as an image. The x axis is a text or date column, the series are number columns;
/// left empty, both are picked from the table, and so is the kind.
/// </summary>
[Widget(TypeId, "Chart", WidgetCategories.Shape, PublishesResult = true, Icon = "BarChart", Keywords = "graph, plot, line, bar, pie, scatter, visualize",
    Description = "Draws a table as a line, bar, stacked bar, scatter or pie chart, shown in the output panel.")]
public sealed class ChartWidget : OutputWidgetBase
{
    /// <summary>The widget's type id.</summary>
    public const string TypeId = "flowchemy.chart";

    /// <summary>The table to draw.</summary>
    [Input("Table", Required = false, Description = "The rows to draw, such as Calculate's result: drawn as they are, with no model. Or link a Hub and write a Request.")]
    public Input<Table> Table { get; } = new();

    /// <summary>The question the chart answers; its title when Title is empty.</summary>
    [Input("Question", Required = false, Description = "The question the chart answers: it becomes the title when Title is empty.")]
    public Input<string> Question { get; } = new();

    /// <summary>The chart: its spec and its SVG.</summary>
    [Output("Chart", Description = "The chart's spec and its SVG drawing.")]
    public Output<Chart> Chart { get; } = new();

    /// <summary>With a Hub: which rows its agent works out for the chart.</summary>
    [Property("Request", Editor = Editors.MultilineText, MaxLength = 4000, Placeholder = "e.g. The number of people in each department.",
        Description = "With a Hub and no table linked: which rows to draw. The Hub's agent works them out. Empty: the Hub's Brief.")]
    public string? Request { get; set; }

    /// <summary>The kind of chart.</summary>
    [Property("Kind", Description = "Auto picks a line over dates, bars over text, and a scatter of two number columns.")]
    public ChartKind Kind { get; set; } = ChartKind.Auto;

    /// <summary>The title.</summary>
    [Property("Title", MaxLength = 200, Placeholder = "e.g. Remaining value by client")]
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
    }

    /// <summary>The version of the drawing: raise it when <c>ChartSvg</c> draws the same spec differently.</summary>
    public const int DrawingVersion = 1;

    /// <inheritdoc />
    /// <remarks>The SVG is kept as a <c>renders/&lt;title&gt;--preview</c> artifact under the spec's hash (DEC-092) and reused.</remarks>
    protected override async Task ExecuteCoreAsync(IWidgetContext context, CancellationToken cancellationToken)
    {
        // Ready rows are drawn as they are; only without them is the Hub's agent asked for rows (R10.15).
        var table = context.Get(Table) ?? await MakeTableAsync(context, Request, [], "Chart", cancellationToken)
            ?? throw new WidgetException("Chart got no table.", "Link a table, such as Calculate's result, or link a Hub and write a Request.");
        var title = (!string.IsNullOrWhiteSpace(Title) ? Title : context.Get(Question))?.Trim() ?? string.Empty;
        var spec = ChartData.Build(table, Kind, X, Columns(Values), title.Length > 200 ? title[..200] : title);
        var key = ArtifactKey.Create("chart-svg", DrawingVersion, inputs: [CanonicalJson.Hash(ArtifactJson.Chart(spec))]);
        var svg = await context.Artifacts.TryGetTextAsync(key, cancellationToken);
        if (svg is null)
        {
            svg = ChartSvg.Draw(spec);
            var drawing = ArtifactDraft.Text(ArtifactFolder.Renders, ArtifactNames.Subject(spec.Title, "chart"), "preview", svg, "image/svg+xml");
            await context.Artifacts.PutAsync(drawing with { Key = key, Sensitivity = ArtifactJson.Highest(table) }, cancellationToken);
        }

        var chart = new Chart(spec, svg);
        context.Set(Chart, chart);
        context.Publish(chart, spec.Title.Length > 0 ? spec.Title : null);
    }

    private static List<string> Columns(string? list) =>
        [.. (list ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
