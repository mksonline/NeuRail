using System.Text;

namespace NeuRail.Core.Rendering;

/// <summary>
/// Writes a <see cref="DocumentPlan"/> as Markdown (R3.3): the subset <see cref="MarkdownBlocks"/> reads, so a written
/// document reads back to the same blocks. Text is escaped, links are only those <see cref="DocumentLinks"/> allows, and
/// a chart becomes its data as a table under its title, since Markdown holds no chart and documents link no remote image.
/// </summary>
public static class MarkdownWriter
{
    /// <summary>Writes the plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>Markdown text with <c>\n</c> line ends, ending in one line break.</returns>
    public static string Write(DocumentPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var text = new StringBuilder();
        if (plan.Title.Length > 0)
        {
            text.Append("# ").Append(Escape(OneLine(plan.Title))).Append("\n\n");
        }

        foreach (var block in plan.Blocks)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    text.Append('#', Math.Clamp(heading.Level, 1, 6)).Append(' ').Append(OneLine(Inline(heading.Runs))).Append("\n\n");
                    break;
                case ParagraphBlock { IsCode: true } code:
                    var body = TextRun.Plain(code.Runs);
                    var fence = body.Contains("```", StringComparison.Ordinal) ? "~~~" : "```";
                    text.Append(fence).Append('\n').Append(body).Append('\n').Append(fence).Append("\n\n");
                    break;
                case ParagraphBlock paragraph:
                    text.Append(Inline(paragraph.Runs)).Append("\n\n");
                    break;
                case ListBlock list:
                    for (var i = 0; i < list.Items.Count; i++)
                    {
                        text.Append(list.Ordered ? $"{i + 1}. " : "- ").Append(OneLine(Inline(list.Items[i]))).Append('\n');
                    }

                    text.Append('\n');
                    break;
                case TableBlock table:
                    Table(text, table);
                    break;
                case ChartBlock chart:
                    Table(text, chart.AsTable() with { Caption = "Chart: " + (chart.Spec.Title.Length > 0 ? chart.Spec.Title : chart.Spec.YLabel) });
                    break;
            }
        }

        return text.ToString().TrimEnd('\n') + "\n";
    }

    /// <summary>Escapes text so Markdown reads it as written.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The escaped text.</returns>
    public static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '#' or '|')
            {
                escaped.Append('\\');
            }

            escaped.Append(c);
        }

        return escaped.ToString();
    }

    private static void Table(StringBuilder text, TableBlock table)
    {
        if (table.Header.Count == 0)
        {
            return;
        }

        if (table.Caption.Length > 0)
        {
            text.Append("**").Append(Escape(OneLine(table.Caption))).Append("**\n\n");
        }

        text.Append("| ").AppendJoin(" | ", table.Header.Select(Cell)).Append(" |\n");
        text.Append('|').AppendJoin('|', table.Header.Select((_, i) => table.IsNumber(i) ? " ---: " : " --- ")).Append("|\n");
        foreach (var row in table.Rows)
        {
            text.Append("| ").AppendJoin(" | ", table.Header.Select((_, i) => Cell(i < row.Count ? row[i] : string.Empty))).Append(" |\n");
        }

        text.Append('\n');
    }

    private static string Cell(string value) => Escape(OneLine(value));

    private static string Inline(IReadOnlyList<TextRun> runs)
    {
        var text = new StringBuilder();
        foreach (var run in runs)
        {
            var body = run.Code ? Code(run.Text) : Escape(run.Text);
            if (run.Link is { } link && DocumentLinks.IsAllowed(link))
            {
                body = $"[{(run.Code ? body : body.Replace("\n", " ", StringComparison.Ordinal))}]({link.Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal)})";
            }

            // Emphasis markers can't sit against spaces, so leading and trailing spaces go outside them.
            var lead = body.Length - body.TrimStart().Length;
            var trail = body.Length - body.TrimEnd().Length;
            var core = body.Trim();
            var marker = (run.Bold ? "**" : string.Empty) + (run.Italic ? "*" : string.Empty);
            text.Append(' ', lead);
            if (core.Length > 0)
            {
                text.Append(marker).Append(core).Append(new string([.. marker.Reverse()]));
            }

            text.Append(' ', core.Length > 0 ? trail : 0);
        }

        return text.ToString();
    }

    private static string Code(string text)
    {
        var one = OneLine(text);
        return one.Contains('`', StringComparison.Ordinal) ? "`` " + one + " ``" : "`" + one + "`";
    }

    private static string OneLine(string text) => text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\n', ' ');
}
