using System.Text;
using System.Text.RegularExpressions;

namespace NeuRail.Core.Rendering;

/// <summary>
/// Reads the Markdown subset documents take (R3.3, DEC-094): headings, paragraphs, bulleted and numbered lists, bold,
/// italic, code, links and pipe tables. Raw HTML is dropped, images become their alt text (no remote image is ever
/// fetched), and links that aren't http, https or mailto become plain text; each of those is noted, so the widget can say
/// what it left out. Nested lists are flattened to one level; block quotes read as paragraphs.
/// </summary>
public static partial class MarkdownBlocks
{
    /// <summary>The longest Markdown text read; the rest is cut and noted.</summary>
    public const int MaxLength = 1_000_000;

    /// <summary>Reads Markdown into blocks.</summary>
    /// <param name="markdown">The text.</param>
    /// <returns>The blocks, and what was left out in plain words (empty when nothing was).</returns>
    public static MarkdownResult Parse(string? markdown)
    {
        var notes = new SortedSet<string>(StringComparer.Ordinal);
        var blocks = new List<DocumentBlock>();
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return new MarkdownResult(blocks, []);
        }

        if (markdown.Length > MaxLength)
        {
            markdown = markdown[..MaxLength];
            notes.Add($"text after the first {MaxLength:N0} characters");
        }

        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var paragraph = new List<string>();
        List<IReadOnlyList<TextRun>>? items = null;
        var ordered = false;

        void EndParagraph()
        {
            if (paragraph.Count > 0)
            {
                var runs = Inline(string.Join(' ', paragraph.Select(line => line.Trim())), notes);
                if (runs.Count > 0)
                {
                    blocks.Add(new ParagraphBlock(runs));
                }

                paragraph.Clear();
            }
        }

        void EndList()
        {
            if (items is { Count: > 0 })
            {
                blocks.Add(new ListBlock(ordered, items));
            }

            items = null;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                EndParagraph();
                EndList();
                continue;
            }

            if (Fence().Match(line) is { Success: true } fence)
            {
                EndParagraph();
                EndList();
                var code = new List<string>();
                var marker = fence.Groups[1].Value;
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith(marker, StringComparison.Ordinal); i++)
                {
                    code.Add(lines[i]);
                }

                blocks.Add(new ParagraphBlock([new TextRun(Clean(string.Join('\n', code))) { Code = true }]));
                continue;
            }

            if (Heading().Match(line) is { Success: true } heading)
            {
                EndParagraph();
                EndList();
                blocks.Add(new HeadingBlock(heading.Groups[1].Length, Inline(heading.Groups[2].Value, notes)));
                continue;
            }

            if (Rule().IsMatch(line))
            {
                EndParagraph();
                EndList();
                continue;
            }

            if (line.Contains('|', StringComparison.Ordinal) && i + 1 < lines.Length && Separator().IsMatch(lines[i + 1]))
            {
                EndParagraph();
                EndList();
                var header = Cells(line);
                var rows = new List<IReadOnlyList<string>>();
                for (i += 2; i < lines.Length && lines[i].Contains('|', StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(lines[i]); i++)
                {
                    var cells = Cells(lines[i]);
                    rows.Add([.. Enumerable.Range(0, header.Count).Select(c => c < cells.Count ? CellText(cells[c], notes) : string.Empty)]);
                }

                i--;
                blocks.Add(new TableBlock(string.Empty, [.. header.Select(cell => CellText(cell, notes))], [.. rows.Take(TableBlock.MaxRows)]));
                continue;
            }

            var bullet = Bullet().Match(line);
            var number = bullet.Success ? Match.Empty : Number().Match(line);
            if (bullet.Success || number.Success)
            {
                EndParagraph();
                var isOrdered = number.Success;
                if (items is not null && isOrdered != ordered)
                {
                    EndList();
                }

                items ??= [];
                ordered = isOrdered;
                items.Add(Inline((bullet.Success ? bullet : number).Groups[1].Value, notes));
                continue;
            }

            if (items is { Count: > 0 } && char.IsWhiteSpace(line[0]))
            {
                // A continuation line of the last item.
                items[^1] = [.. items[^1], new TextRun(" "), .. Inline(line.Trim(), notes)];
                continue;
            }

            EndList();
            if (Html().IsMatch(line.TrimStart()) && HtmlTag().Replace(line, string.Empty).Trim().Length == 0)
            {
                notes.Add("raw HTML");
                continue;
            }

            paragraph.Add(Quote().Replace(line, string.Empty));
        }

        EndParagraph();
        EndList();
        return new MarkdownResult(blocks.Count > DocumentPlan.MaxBlocks ? blocks[..DocumentPlan.MaxBlocks] : blocks, [.. notes]);
    }

    /// <summary>Reads one line's inline Markdown into runs: bold, italic, code and links.</summary>
    /// <param name="text">The text.</param>
    /// <param name="notes">Where what was left out is noted.</param>
    /// <returns>The runs; neighbours with the same emphasis are joined.</returns>
    internal static IReadOnlyList<TextRun> Inline(string text, ISet<string> notes)
    {
        var runs = new List<TextRun>();
        var current = new StringBuilder();
        bool bold = false, italic = false;

        void Flush()
        {
            if (current.Length > 0)
            {
                Add(runs, new TextRun(current.ToString()) { Bold = bold, Italic = italic });
                current.Clear();
            }
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && IsEscapable(text[i + 1]))
            {
                current.Append(text[++i]);
                continue;
            }

            if (c == '`' && text.IndexOf('`', i + 1) is var close and > 0)
            {
                Flush();
                Add(runs, new TextRun(Clean(text[(i + 1)..close])) { Code = true, Bold = bold, Italic = italic });
                i = close;
                continue;
            }

            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[' && LinkAt(text, i + 1) is { } image)
            {
                // No image is fetched or embedded from Markdown: its alt text stays.
                notes.Add("images");
                current.Append(image.Text);
                i = image.End;
                continue;
            }

            if (c == '[' && LinkAt(text, i) is { } link)
            {
                Flush();
                var address = link.Address.Trim().Trim('<', '>');
                if (DocumentLinks.IsAllowed(address))
                {
                    Add(runs, new TextRun(Clean(link.Text)) { Bold = bold, Italic = italic, Link = address });
                }
                else
                {
                    notes.Add("links that aren't http, https or mailto");
                    current.Append(link.Text);
                }

                i = link.End;
                continue;
            }

            if (c == '<' && AutoLink().Match(text, i) is { Success: true } auto && auto.Index == i)
            {
                Flush();
                Add(runs, new TextRun(auto.Groups[1].Value) { Bold = bold, Italic = italic, Link = auto.Groups[1].Value });
                i += auto.Length - 1;
                continue;
            }

            if (c == '<' && HtmlTag().Match(text, i) is { Success: true } tag && tag.Index == i)
            {
                notes.Add("raw HTML");
                i += tag.Length - 1;
                continue;
            }

            if ((c == '*' || c == '_') && i + 1 < text.Length && text[i + 1] == c
                && (bold || text.IndexOf(new string(c, 2), i + 2, StringComparison.Ordinal) > i + 2))
            {
                // ** or __ opens bold only when it closes later, and always closes it.
                Flush();
                bold = !bold;
                i++;
                continue;
            }

            if ((c == '*' || (c == '_' && (italic || i == 0 || !char.IsLetterOrDigit(text[i - 1]))))
                && (italic ? !char.IsWhiteSpace(text[i - 1]) : i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]) && text.IndexOf(c, i + 1) > i + 1))
            {
                // * or _ opens italic only before a word and when it closes later, and closes it only after one, as in
                // CommonMark (so "a * b" inside italic stays); an _ inside a word stays.
                Flush();
                italic = !italic;
                continue;
            }

            current.Append(c);
        }

        Flush();
        return runs;
    }

    // Joins a run to the last one when they look the same.
    private static void Add(List<TextRun> runs, TextRun run)
    {
        if (run.Text.Length == 0)
        {
            return;
        }

        if (runs.Count > 0 && runs[^1] is var last && last with { Text = run.Text } == run && last.Link is null && !last.Code)
        {
            runs[^1] = last with { Text = last.Text + run.Text };
            return;
        }

        runs.Add(run with { Text = Clean(run.Text) });
    }

    // [text](address) at a position: the text, the address and where it ends.
    private static (string Text, string Address, int End)? LinkAt(string text, int start)
    {
        var close = text.IndexOf("](", start + 1, StringComparison.Ordinal);
        if (close < 0 || text.IndexOf('\n', start, close - start) >= 0)
        {
            return null;
        }

        // The address ends at its balanced closing parenthesis, as in CommonMark, so (1) inside it stays in it.
        var depth = 0;
        for (var end = close + 2; end < text.Length && text[end] != '\n'; end++)
        {
            if (text[end] == '(')
            {
                depth++;
            }
            else if (text[end] == ')' && depth-- == 0)
            {
                return (text[(start + 1)..close], text[(close + 2)..end], end);
            }
        }

        return null;
    }

    private static List<string> Cells(string line)
    {
        var trimmed = line.Trim();
        trimmed = trimmed.StartsWith('|') ? trimmed[1..] : trimmed;
        trimmed = trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal) ? trimmed[..^1] : trimmed;
        return [.. CellSplit().Split(trimmed).Select(cell => cell.Replace("\\|", "|", StringComparison.Ordinal).Trim())];
    }

    // A table cell's plain text: its emphasis and links are dropped, what isn't allowed is noted.
    private static string CellText(string cell, ISet<string> notes) => TextRun.Plain(Inline(cell, notes));

    // Control characters (but tab and line breaks) are dropped; writers never see them.
    private static string Clean(string text) =>
        text.Any(c => char.IsControl(c) && c is not ('\n' or '\t')) ? new string([.. text.Where(c => !char.IsControl(c) || c is '\n' or '\t')]) : text;

    private static bool IsEscapable(char c) => c is '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '(' or ')' or '#' or '+' or '-' or '.' or '!' or '|' or '<' or '>';

    [GeneratedRegex(@"^\s{0,3}(```|~~~)")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^\s*\|?\s*:?-{1,}:?\s*(\|\s*:?-{1,}:?\s*)*\|?\s*$")]
    private static partial Regex Separator();

    [GeneratedRegex(@"^\s*[-*+]\s+(.*)$")]
    private static partial Regex Bullet();

    [GeneratedRegex(@"^\s*\d{1,9}[.)]\s+(.*)$")]
    private static partial Regex Number();

    [GeneratedRegex(@"^\s{0,3}>\s?")]
    private static partial Regex Quote();

    [GeneratedRegex(@"^</?[A-Za-z][A-Za-z0-9-]*(\s|/?>|$)")]
    private static partial Regex Html();

    [GeneratedRegex(@"</?[A-Za-z][A-Za-z0-9-]*(\s[^<>]*)?/?>|<!--.*?-->")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"<((?:https?://|mailto:)[^\s<>""]+)>")]
    private static partial Regex AutoLink();

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSplit();
}

/// <summary>What <see cref="MarkdownBlocks.Parse"/> read.</summary>
/// <param name="Blocks">The blocks.</param>
/// <param name="LeftOut">What was left out, in plain words such as <c>raw HTML</c>; empty when nothing was.</param>
public sealed record MarkdownResult(IReadOnlyList<DocumentBlock> Blocks, IReadOnlyList<string> LeftOut);
