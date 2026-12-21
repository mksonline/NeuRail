using System.Globalization;
using System.Text;
using NeuRail.Core.Rendering;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace NeuRail.Infrastructure.Documents;

/// <summary>
/// Writes a <see cref="DocumentPlan"/> as an A4 PDF with PdfPig's builder (Apache-2.0, R3.3) in the standard Helvetica and
/// Courier fonts (Q12): nothing is embedded or fetched. Text wraps at word breaks, tables repeat their header on each page,
/// charts are drawn as vectors from <see cref="ChartGeometry"/>, and links are clickable only where
/// <see cref="DocumentLinks"/> allows. The standard fonts show Latin text without most accents: see <see cref="Printable"/>.
/// </summary>
internal sealed class PdfDocumentWriter
{
    /// <summary>
    /// The characters beyond ASCII that PdfPig writes correctly in the standard fonts (checked by writing and reading each
    /// back). Accented letters such as é are written with the wrong code by PdfPig 0.1.16, so they lose their accent instead.
    /// </summary>
    internal const string Printable = "¡¢£¤¥§¨ª«¯´¶·¸º»¿ÆØßæø‚ƒ„…†‡ˆ‰‹Œ‘’“”•–—˜›œıŁłﬁﬂ⁄";

    private const double Margin = 56;
    private const double BodySize = 10.5;
    private const double TableSize = 9;
    private const double CodeSize = 9;
    private const double CellPadding = 4;

    private readonly PdfDocumentBuilder _builder = new();
    private readonly Font _regular;
    private readonly Font _bold;
    private readonly Font _italic;
    private readonly Font _boldItalic;
    private readonly Font _mono;
    private readonly Dictionary<(int Font, char Character), double> _widths = [];
    private readonly HashSet<string> _notes = new(StringComparer.Ordinal);
    private PdfPageBuilder _page;
    private double _y;
    private int _replaced;
    private int _accents;
    private int _cut;

    private PdfDocumentWriter()
    {
        _regular = new Font(_builder.AddStandard14Font(Standard14Font.Helvetica), 0);
        _bold = new Font(_builder.AddStandard14Font(Standard14Font.HelveticaBold), 1);
        _italic = new Font(_builder.AddStandard14Font(Standard14Font.HelveticaOblique), 2);
        _boldItalic = new Font(_builder.AddStandard14Font(Standard14Font.HelveticaBoldOblique), 3);
        _mono = new Font(_builder.AddStandard14Font(Standard14Font.Courier), 4);
        _page = _builder.AddPage(PageSize.A4);
        _y = Margin;
    }

    private double PageWidth => _page.PageSize.Width;

    private double PageHeight => _page.PageSize.Height;

    private double ContentWidth => PageWidth - (2 * Margin);

    /// <summary>Writes the PDF.</summary>
    /// <param name="plan">The document.</param>
    /// <param name="output">Where it goes; left open.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Notes on what was changed, such as characters the standard fonts can't show.</returns>
    public static async Task<IReadOnlyList<string>> WriteAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(output);
        var writer = new PdfDocumentWriter();
        var bytes = writer.Write(plan, cancellationToken);
        await output.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        return writer.Notes();
    }

    /// <summary>Text the standard fonts can show: accents dropped, a few signs spelled out, anything else as <c>?</c>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="replaced">Counts characters shown as <c>?</c>.</param>
    /// <param name="accents">Counts letters that lost an accent.</param>
    /// <returns>The printable text, without line breaks.</returns>
    internal static string Printed(string text, ref int replaced, ref int accents)
    {
        if (text.All(IsPrintable))
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (IsPrintable(c))
            {
                result.Append(c);
                continue;
            }

            var spelled = c switch
            {
                '\t' => "    ",
                ' ' or ' ' or ' ' or ' ' or ' ' or ' ' => " ",
                '­' or '​' or '‌' or '‍' or '﻿' or '\r' or '\n' => string.Empty,
                '€' => "EUR",
                '©' => "(c)",
                '®' => "(R)",
                '™' => "TM",
                '±' => "+/-",
                '×' => "x",
                '÷' => "/",
                '→' => "->",
                '←' => "<-",
                '≤' => "<=",
                '≥' => ">=",
                '≠' => "!=",
                '¼' => "1/4",
                '½' => "1/2",
                '¾' => "3/4",
                '²' => "2",
                '³' => "3",
                '¹' => "1",
                '°' => " deg",
                '¦' => "|",
                '¬' => "-",
                _ => null,
            };
            if (spelled is not null)
            {
                result.Append(spelled);
                continue;
            }

            if (char.IsSurrogate(c))
            {
                // A character outside the first plane, such as an emoji, is one ? for its two halves.
                i += char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 1 : 0;
                replaced++;
                result.Append('?');
                continue;
            }

            if (Bare(c) is { } bare)
            {
                accents++;
                result.Append(bare);
                continue;
            }

            replaced++;
            result.Append('?');
        }

        return result.ToString();
    }

    private static bool IsPrintable(char c) => c is >= ' ' and <= '~' || Printable.Contains(c, StringComparison.Ordinal);

    // The letter without its accents (é → e, Å → A), when what is left is printable.
    private static string? Bare(char c)
    {
        var decomposed = c.ToString().Normalize(NormalizationForm.FormD);
        var bare = new string([.. decomposed.Where(part => CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark)]);
        return bare.Length > 0 && bare != c.ToString() && bare.All(IsPrintable) ? bare : null;
    }

    private IReadOnlyList<string> Notes()
    {
        if (_accents > 0)
        {
            _notes.Add($"The PDF's standard fonts show {_accents} accented letter{(_accents == 1 ? string.Empty : "s")} without the accent; the Word and Markdown files keep them.");
        }

        if (_replaced > 0)
        {
            _notes.Add($"The PDF's standard fonts can't show {_replaced} character{(_replaced == 1 ? string.Empty : "s")} (such as other scripts or emoji); they appear as ?.");
        }

        if (_cut > 0)
        {
            _notes.Add($"{_cut} table cell{(_cut == 1 ? " was" : "s were")} too long for one page and cut short in the PDF.");
        }

        return [.. _notes];
    }

    private byte[] Write(DocumentPlan plan, CancellationToken cancellationToken)
    {
        if (plan.Title.Length > 0)
        {
            _builder.DocumentInformation.Title = Print(plan.Title);
            Flow([new Piece(plan.Title, _bold, null)], 20, 0, spaceBefore: 0, spaceAfter: 10);
        }

        foreach (var block in plan.Blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (block)
            {
                case HeadingBlock heading:
                    var (size, before) = Math.Clamp(heading.Level, 1, 3) switch { 1 => (16d, 14d), 2 => (13.5d, 10d), _ => (12d, 8d) };
                    Flow(Pieces(heading.Runs, bold: true), size, 0, before, 4, keepWithNext: true);
                    break;
                case ParagraphBlock paragraph when paragraph.IsCode:
                    Code(TextRun.Plain(paragraph.Runs));
                    break;
                case ParagraphBlock paragraph:
                    Flow(Pieces(paragraph.Runs), BodySize, 0, 0, 6);
                    break;
                case ListBlock list:
                    for (var i = 0; i < list.Items.Count; i++)
                    {
                        Flow(Pieces(list.Items[i]), BodySize, 18, 0, 3, marker: list.Ordered ? $"{i + 1}." : "•");
                    }

                    _y += 4;
                    break;
                case TableBlock table:
                    Table(table);
                    break;
                case ChartBlock chart:
                    Chart(chart.Spec);
                    break;
            }
        }

        return _builder.Build();
    }

    private string Print(string text) => Printed(text, ref _replaced, ref _accents);

    private List<Piece> Pieces(IReadOnlyList<TextRun> runs, bool bold = false) =>
        [.. runs.Select(run => new Piece(run.Text, run.Code ? _mono : FontFor(bold || run.Bold, run.Italic), run.Link is { } link && DocumentLinks.IsAllowed(link) ? link : null))];

    private Font FontFor(bool bold, bool italic) => (bold, italic) switch
    {
        (true, true) => _boldItalic,
        (true, false) => _bold,
        (false, true) => _italic,
        _ => _regular,
    };

    private void NewPage()
    {
        _page = _builder.AddPage(PageSize.A4);
        _y = Margin;
    }

    private void Room(double height)
    {
        if (_y + height > PageHeight - Margin && _y > Margin)
        {
            NewPage();
        }
    }

    // Wraps the pieces into lines inside the margins (less the indent) and writes them.
    private void Flow(IReadOnlyList<Piece> pieces, double size, double indent, double spaceBefore, double spaceAfter, string? marker = null, bool keepWithNext = false)
    {
        var leading = size * 1.3;
        var lines = Wrap(pieces, size, ContentWidth - indent);
        _y += _y > Margin ? spaceBefore : 0;
        Room(leading * (keepWithNext ? 3 : 1));
        for (var i = 0; i < lines.Count; i++)
        {
            Room(leading);
            var baseline = PageHeight - _y - size;
            if (i == 0 && marker is not null)
            {
                _page.AddText(marker, size, new PdfPoint(Margin + indent - Width(marker, _regular, size) - 6, baseline), _regular.Added);
            }

            var x = Margin + indent;
            foreach (var placed in lines[i])
            {
                if (placed.Link is not null)
                {
                    _page.SetTextAndFillColor(5, 99, 193);
                }

                _page.AddText(placed.Text, size, new PdfPoint(x, baseline), placed.Font.Added);
                if (placed.Link is not null)
                {
                    _page.SetTextAndFillColor(0, 0, 0);
                    _page.AddLink(placed.Link, new PdfRectangle(x, baseline - (size * 0.25), x + placed.Width, baseline + size));
                }

                x += placed.Width;
            }

            _y += leading;
        }

        _y += spaceAfter;
    }

    private List<List<Placed>> Wrap(IReadOnlyList<Piece> pieces, double size, double width)
    {
        var lines = new List<List<Placed>> { new() };
        var x = 0.0;
        foreach (var piece in pieces)
        {
            var paragraphs = piece.Text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
            for (var p = 0; p < paragraphs.Length; p++)
            {
                if (p > 0)
                {
                    lines.Add([]);
                    x = 0;
                }

                foreach (var token in Tokens(Print(paragraphs[p])))
                {
                    var tokenWidth = Width(token, piece.Font, size);
                    if (token == " ")
                    {
                        if (lines[^1].Count > 0 && x + tokenWidth <= width)
                        {
                            Add(lines[^1], token, piece, tokenWidth);
                            x += tokenWidth;
                        }

                        continue;
                    }

                    if (x + tokenWidth > width && lines[^1].Count > 0)
                    {
                        Trim(lines[^1], size);
                        lines.Add([]);
                        x = 0;
                    }

                    // A word longer than the line is broken where it fills the line.
                    var rest = token;
                    while (Width(rest, piece.Font, size) > width && rest.Length > 1)
                    {
                        var fit = 1;
                        while (fit < rest.Length && Width(rest[..(fit + 1)], piece.Font, size) <= width)
                        {
                            fit++;
                        }

                        Add(lines[^1], rest[..fit], piece, Width(rest[..fit], piece.Font, size));
                        lines.Add([]);
                        rest = rest[fit..];
                    }

                    var restWidth = Width(rest, piece.Font, size);
                    Add(lines[^1], rest, piece, restWidth);
                    x = lines[^1].Sum(placed => placed.Width);
                }
            }
        }

        return lines;
    }

    private void Trim(List<Placed> line, double size)
    {
        if (line.Count > 0 && line[^1].Text.EndsWith(' '))
        {
            var last = line[^1];
            var text = last.Text.TrimEnd(' ');
            line[^1] = last with { Text = text, Width = Width(text, last.Font, size) };
        }
    }

    // Adjacent words in the same font and link become one piece of text, so the PDF holds few, long text runs.
    private static void Add(List<Placed> line, string text, Piece piece, double width)
    {
        if (line.Count > 0 && line[^1].Font == piece.Font && line[^1].Link == piece.Link)
        {
            line[^1] = line[^1] with { Text = line[^1].Text + text, Width = line[^1].Width + width };
        }
        else
        {
            line.Add(new Placed(text, piece.Font, piece.Link, width));
        }
    }

    private static IEnumerable<string> Tokens(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ')
            {
                if (i > start)
                {
                    yield return text[start..i];
                }

                yield return " ";
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            yield return text[start..];
        }
    }

    private double Width(string text, Font font, double size)
    {
        var total = 0.0;
        foreach (var c in text)
        {
            if (!_widths.TryGetValue((font.Index, c), out var width))
            {
                var letters = _page.MeasureText(c.ToString(), 1000, new PdfPoint(0, 0), font.Added);
                width = letters.Count == 0 ? 0 : (letters[^1].EndBaseLine.X - letters[0].StartBaseLine.X) / 1000;
                _widths[(font.Index, c)] = width;
            }

            total += width;
        }

        return total * size;
    }

    private void Code(string text)
    {
        var leading = CodeSize * 1.25;
        var lines = Wrap([new Piece(text, _mono, null)], CodeSize, ContentWidth - 12);
        foreach (var line in lines)
        {
            Room(leading);
            _page.SetTextAndFillColor(242, 242, 242);
            _page.SetStrokeColor(242, 242, 242);
            _page.DrawRectangle(new PdfPoint(Margin, PageHeight - _y - leading), ContentWidth, leading, 0.1, true);
            _page.SetTextAndFillColor(0, 0, 0);
            var x = Margin + 6;
            foreach (var placed in line)
            {
                _page.AddText(placed.Text, CodeSize, new PdfPoint(x, PageHeight - _y - CodeSize), placed.Font.Added);
                x += placed.Width;
            }

            _y += leading;
        }

        _y += 6;
    }

    private void Table(TableBlock table)
    {
        var columns = Math.Max(table.Header.Count, 1);
        var weights = Enumerable.Range(0, columns)
            .Select(i => (double)Math.Clamp(table.Rows.Select(row => i < row.Count ? row[i].Length : 0).Append(i < table.Header.Count ? table.Header[i].Length : 0).Max(), 4, 30))
            .ToList();
        var widths = weights.Select(weight => ContentWidth * weight / weights.Sum()).ToList();
        if (table.Caption.Length > 0)
        {
            Flow([new Piece(table.Caption, _bold, null)], BodySize, 0, 4, 3, keepWithNext: true);
        }

        Row(table, table.Header, widths, header: true);
        foreach (var row in table.Rows)
        {
            if (Row(table, row, widths, header: false))
            {
                Row(table, table.Header, widths, header: true);
                Row(table, row, widths, header: false);
            }
        }

        _y += 8;
    }

    // Writes a row; returns true, writing nothing, when the row needs a new page first (the caller repeats the header).
    private bool Row(TableBlock table, IReadOnlyList<string> cells, List<double> widths, bool header)
    {
        var font = header ? _bold : _regular;
        var leading = TableSize * 1.25;
        var maxLines = (int)((PageHeight - (2 * Margin) - (4 * leading) - (2 * CellPadding)) / leading);
        var wrapped = widths.Select((width, i) =>
        {
            var lines = Wrap([new Piece(i < cells.Count ? cells[i] : string.Empty, font, null)], TableSize, width - (2 * CellPadding));
            if (lines.Count > maxLines)
            {
                _cut++;
                lines = lines[..maxLines];
            }

            return lines;
        }).ToList();
        var height = (wrapped.Max(lines => lines.Count) * leading) + (2 * CellPadding);
        if (_y + height > PageHeight - Margin && _y > Margin + 1)
        {
            if (header)
            {
                NewPage();
            }
            else
            {
                NewPage();
                return true;
            }
        }

        var x = Margin;
        var top = PageHeight - _y;
        _page.SetStrokeColor(191, 191, 191);
        for (var i = 0; i < widths.Count; i++)
        {
            if (header)
            {
                _page.SetTextAndFillColor(242, 242, 242);
                _page.DrawRectangle(new PdfPoint(x, top - height), widths[i], height, 0.5, true);
                _page.SetTextAndFillColor(0, 0, 0);
            }
            else
            {
                _page.DrawRectangle(new PdfPoint(x, top - height), widths[i], height, 0.5, false);
            }

            for (var line = 0; line < wrapped[i].Count; line++)
            {
                var lineWidth = wrapped[i][line].Sum(placed => placed.Width);
                var cellX = table.IsNumber(i) && !header ? x + widths[i] - CellPadding - lineWidth : x + CellPadding;
                foreach (var placed in wrapped[i][line])
                {
                    _page.AddText(placed.Text, TableSize, new PdfPoint(cellX, top - CellPadding - TableSize - (line * leading)), placed.Font.Added);
                    cellX += placed.Width;
                }
            }

            x += widths[i];
        }

        _y += height;
        return false;
    }

    private void Chart(Core.Data.ChartSpec spec)
    {
        var drawing = ChartGeometry.Layout(spec);
        var scale = ContentWidth / drawing.Width;
        var height = drawing.Height * scale;
        Room(height + 8);
        var top = _y;
        PdfPoint At(double x, double y) => new(Margin + (x * scale), PageHeight - top - (y * scale));
        foreach (var shape in drawing.Shapes)
        {
            switch (shape)
            {
                case ChartRect rect when rect.Height > 0 && rect.Width > 0:
                    Colour(rect.Fill, fill: true, stroke: true);
                    _page.DrawRectangle(At(rect.X, rect.Y + rect.Height), rect.Width * scale, rect.Height * scale, 0.1, true);
                    break;
                case ChartLine line:
                    Colour(line.Stroke, fill: false, stroke: true);
                    _page.DrawLine(At(line.X1, line.Y1), At(line.X2, line.Y2), line.StrokeWidth * scale);
                    break;
                case ChartPolyline polyline:
                    Colour(polyline.Stroke, fill: false, stroke: true);
                    for (var i = 1; i < polyline.Points.Count; i++)
                    {
                        _page.DrawLine(At(polyline.Points[i - 1].X, polyline.Points[i - 1].Y), At(polyline.Points[i].X, polyline.Points[i].Y), polyline.StrokeWidth * scale);
                    }

                    break;
                case ChartCircle circle:
                    Colour(circle.Fill, fill: true, stroke: false);
                    _page.SetStrokeColor(255, 255, 255);
                    _page.DrawCircle(At(circle.Cx, circle.Cy), circle.Radius * 2 * scale, 1.5 * scale, true);
                    break;
                case ChartWedge wedge:
                    Wedge(wedge, scale, At);
                    break;
                case ChartText text:
                    var font = text.Bold ? _bold : _regular;
                    var printed = Print(text.Text);
                    var size = text.Size * scale;
                    var width = Width(printed, font, size);
                    var point = At(text.X, text.Y);
                    var x = text.Anchor switch { ChartTextAnchor.Middle => point.X - (width / 2), ChartTextAnchor.End => point.X - width, _ => point.X };
                    Colour(text.Fill, fill: true, stroke: false);
                    _page.AddText(printed, size, new PdfPoint(x, point.Y), font.Added);
                    break;
            }
        }

        _page.SetTextAndFillColor(0, 0, 0);
        _page.SetStrokeColor(0, 0, 0);
        _y = top + height + 8;
    }

    // A slice as a fan of thin triangles (the builder draws no arcs), outlined in white like the SVG.
    private void Wedge(ChartWedge wedge, double scale, Func<double, double, PdfPoint> at)
    {
        Colour(wedge.Fill, fill: true, stroke: true);
        var centre = at(wedge.Cx, wedge.Cy);
        if (wedge.IsWhole)
        {
            _page.DrawCircle(centre, wedge.Radius * 2 * scale, 0.1, true);
            return;
        }

        PdfPoint Edge(double angle) => at(wedge.Cx + (wedge.Radius * Math.Cos(angle)), wedge.Cy + (wedge.Radius * Math.Sin(angle)));
        var steps = Math.Max(2, (int)Math.Ceiling(wedge.Sweep / (Math.PI / 36)));
        for (var i = 0; i < steps; i++)
        {
            _page.DrawTriangle(centre, Edge(wedge.Start + (wedge.Sweep * i / steps)), Edge(wedge.Start + (wedge.Sweep * (i + 1) / steps)), 0.3, true);
        }

        _page.SetStrokeColor(255, 255, 255);
        _page.DrawLine(centre, Edge(wedge.Start), 2 * scale);
        _page.DrawLine(centre, Edge(wedge.Start + wedge.Sweep), 2 * scale);
    }

    private void Colour(string hex, bool fill, bool stroke)
    {
        var value = int.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var (r, g, b) = ((byte)(value >> 16), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF));
        if (fill)
        {
            _page.SetTextAndFillColor(r, g, b);
        }

        if (stroke)
        {
            _page.SetStrokeColor(r, g, b);
        }
    }

    private sealed record Font(PdfDocumentBuilder.AddedFont Added, int Index);

    private sealed record Piece(string Text, Font Font, string? Link);

    private sealed record Placed(string Text, Font Font, string? Link, double Width);
}
