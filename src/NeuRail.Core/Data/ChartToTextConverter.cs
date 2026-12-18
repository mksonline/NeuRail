using System.Text;

namespace NeuRail.Core.Data;

/// <summary>
/// The built-in <c>chart</c> → <c>text</c> converter: a line with the kind and the title, then the spec's data as a
/// Markdown table (a label column and a column per series), at most <see cref="TableLimits.TextRows"/> rows. The Step
/// Inspector's preview uses it. Use it through <see cref="BuiltInDataTypes.ChartToText"/>.
/// </summary>
internal sealed class ChartToTextConverter : IDataConverter
{
    /// <inheritdoc />
    public string FromDataType => BuiltInDataTypes.Chart.Id;

    /// <inheritdoc />
    public string ToDataType => BuiltInDataTypes.Text.Id;

    /// <inheritdoc />
    public object Convert(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var spec = ((Chart)value).Spec;
        var text = new StringBuilder("Chart · ").Append(spec.Kind.ToString().ToLowerInvariant());
        if (spec.Title.Length > 0)
        {
            text.Append(" · ").Append(Cell(spec.Title));
        }

        text.Append("\n\n| ").Append(Cell(spec.XLabel.Length > 0 ? spec.XLabel : "label"));
        if (spec.X is not null)
        {
            text.Append(" | x");
        }

        foreach (var series in spec.Series)
        {
            text.Append(" | ").Append(Cell(series.Name));
        }

        text.Append(" |\n|---").Append(string.Concat(Enumerable.Repeat("|---:", spec.Series.Count + (spec.X is null ? 0 : 1)))).Append("|\n");
        for (var i = 0; i < spec.Labels.Count && i < TableLimits.TextRows; i++)
        {
            text.Append("| ").Append(Cell(spec.Labels[i]));
            if (spec.X is not null)
            {
                text.Append(" | ").Append(Table.CellText(spec.X[i]));
            }

            foreach (var series in spec.Series)
            {
                text.Append(" | ").Append(Table.CellText(i < series.Values.Count ? series.Values[i] : null));
            }

            text.Append(" |\n");
        }

        return text.ToString().TrimEnd();
    }

    private static string Cell(string text) => TableToTextConverter.Cell(text);
}
