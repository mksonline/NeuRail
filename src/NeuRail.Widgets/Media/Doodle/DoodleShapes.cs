using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>
/// Turns a scene part into a doodle element in its box (M13.2 plan §5 "Strokes"): text wrapped to its box for hand
/// lettering, charts redrawn from their rows (bars and slices in the order the narration names their categories,
/// highlighted ones in accent, axes from zero, numbers in the chart writers' format), reduced tables as a grid, pictures
/// fitted without stretching, and doodles scaled into their box.
/// </summary>
internal static class DoodleShapes
{
    /// <summary>The width of an average letter as a share of the font size, for wrapping.</summary>
    public const double LetterWidth = 0.55;

    private const double Pen = 5;

    /// <summary>The element for a part.</summary>
    /// <param name="part">The part.</param>
    /// <param name="box">Its box.</param>
    /// <param name="order">Categories in the order the narration names them.</param>
    /// <param name="simplified">Whether to simplify strokes (drafts).</param>
    /// <returns>The element.</returns>
    public static DoodleElement Element(ScenePart part, DoodleBox box, IReadOnlyList<string> order, bool simplified)
    {
        var element = part.Type switch
        {
            "chart" when part.Chart is { } chart => Chart(part.Id, chart, part.Element, box, order),
            "table" when part.Table is { } table => Table(part.Id, table, box),
            "image" when part.Picture is { } picture => new DoodleElement(part.Id, DoodleElementKind.Image, Fit(picture.Content.Span, box)) { Image = picture },
            "doodle" => Doodle(part.Id, part.Doodle ?? string.Empty, box),
            "title" => Text(part.Id, part.Text ?? string.Empty, box, 72, null),
            "text" => Text(part.Id, part.Text ?? string.Empty, box, 80, null),
            "bullet" => Text(part.Id, Bullets(part.Text ?? string.Empty), box, 46, null),
            _ => Text(part.Id, part.Text ?? string.Empty, Inset(box, 24), 56, Frame(box)),
        };
        return simplified ? Simplify(element) : element;
    }

    /// <summary>Wraps text to a width, at word boundaries; explicit line breaks are kept.</summary>
    /// <param name="text">The text.</param>
    /// <param name="width">The width in board units.</param>
    /// <param name="size">The font size.</param>
    /// <returns>The lines.</returns>
    public static List<string> Wrap(string text, double width, double size)
    {
        var perLine = Math.Max(4, (int)(width / (size * LetterWidth)));
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            var line = string.Empty;
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : line + " " + word;
                if (candidate.Length > perLine && line.Length > 0)
                {
                    lines.Add(line);
                    line = word.Length > perLine ? word[..perLine] : word;
                }
                else
                {
                    line = candidate.Length > perLine ? candidate[..perLine] : candidate;
                }
            }

            lines.Add(line);
        }

        return lines;
    }

    private static DoodleElement Text(string id, string text, DoodleBox box, double size, IReadOnlyList<DoodleStroke>? strokes)
    {
        var lines = Wrap(text, box.W, size);
        while (lines.Count * size * 1.25 > box.H && size > 22)
        {
            size *= 0.9;
            lines = Wrap(text, box.W, size);
        }

        var fit = Math.Max(1, (int)(box.H / (size * 1.25)));
        if (lines.Count > fit)
        {
            lines = [.. lines.Take(fit)];
            lines[^1] = lines[^1].TrimEnd('.', ',') + "…";
        }

        return new DoodleElement(id, DoodleElementKind.Text, box) { Lines = lines, FontSize = Math.Round(size, 1), Strokes = strokes ?? [] };
    }

    private static string Bullets(string text) => string.Join('\n', text.Split('\n').Select(line => "- " + line.Trim()));

    private static DoodleBox Inset(DoodleBox box, double by) => new(box.X + by, box.Y + by, Math.Max(10, box.W - (2 * by)), Math.Max(10, box.H - (2 * by)));

    private static List<DoodleStroke> Frame(DoodleBox box) =>
        [new([new(box.X, box.Y), new(box.X + box.W, box.Y), new(box.X + box.W, box.Y + box.H), new(box.X, box.Y + box.H)], Pen, DoodleInk.Ink) { Closed = true }];

    // A picture fitted inside its box, centred, keeping its proportions.
    private static DoodleBox Fit(ReadOnlySpan<byte> content, DoodleBox box)
    {
        if (PictureHeader.Size(content) is not ({ } width, { } height) || width <= 0 || height <= 0)
        {
            return box;
        }

        var scale = Math.Min(box.W / width, box.H / height);
        var (w, h) = (width * scale, height * scale);
        return new DoodleBox(box.X + ((box.W - w) / 2), box.Y + ((box.H - h) / 2), w, h);
    }

    private static DoodleElement Doodle(string id, string name, DoodleBox box)
    {
        var side = Math.Min(box.W, box.H);
        var (x, y) = (box.X + ((box.W - side) / 2), box.Y + ((box.H - side) / 2));
        var strokes = DoodleLibrary.Shape(name).Select(shape => new DoodleStroke([.. shape.Points.Select(p => new DoodlePoint(x + (p.X * side), y + (p.Y * side)))], Math.Max(4, side / 60), DoodleInk.Ink) { Closed = shape.Closed }).ToList();
        return new DoodleElement(id, DoodleElementKind.Path, box) { Strokes = strokes };
    }

    // A chart from its rows: pie and donut as slices, line as lines, bar as horizontal bars, the rest as columns.
    private static DoodleElement Chart(string id, ChartSpec spec, DeckElement? element, DoodleBox box, IReadOnlyList<string> order)
    {
        var highlight = (element?.Highlight ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var labels = spec.Labels;
        var sequence = order.Select(category => labels.ToList().FindIndex(label => string.Equals(label, category, StringComparison.OrdinalIgnoreCase)))
            .Where(index => index >= 0).Distinct().ToList();
        sequence.AddRange(Enumerable.Range(0, labels.Count).Where(index => !sequence.Contains(index)));
        var strokes = new List<DoodleStroke>();
        var texts = new List<DoodleLabel>();
        var type = element?.ChartType ?? "column";
        if (type is "pie" or "donut" || spec.Kind == ChartKind.Pie)
        {
            Pie(spec, box, sequence, highlight, strokes, texts);
        }
        else if (type == "line" || spec.Kind == ChartKind.Line)
        {
            Line(spec, box, highlight, strokes, texts);
        }
        else
        {
            Bars(spec, box, sequence, highlight, horizontal: type == "bar", strokes, texts);
        }

        return new DoodleElement(id, DoodleElementKind.Path, box) { Strokes = strokes, Labels = texts };
    }

    private static void Bars(ChartSpec spec, DoodleBox box, List<int> sequence, HashSet<string> highlight, bool horizontal, List<DoodleStroke> strokes, List<DoodleLabel> texts)
    {
        var series = spec.Series.Take(3).ToList();
        var values = series.SelectMany(item => item.Values).OfType<decimal>().Select(value => (double)value).ToList();
        var (min, max, _) = ChartGeometry.Ticks(Math.Min(0, values.DefaultIfEmpty(0).Min()), Math.Max(0, values.DefaultIfEmpty(1).Max()));
        var labelSize = Math.Clamp(box.H / 18, 18, 34);
        var plot = horizontal ? new DoodleBox(box.X + (box.W * 0.25), box.Y + 10, box.W * 0.68, box.H - 20) : new DoodleBox(box.X + 20, box.Y + labelSize + 16, box.W - 40, box.H - (2 * labelSize) - 40);
        var count = Math.Max(1, spec.Labels.Count);
        var band = (horizontal ? plot.H : plot.W) / count;
        var bar = band * 0.7 / Math.Max(1, series.Count);
        double Scale(double value) => (value - min) / Math.Max(1e-9, max - min) * (horizontal ? plot.W : plot.H);
        var zero = Scale(0);
        strokes.Add(horizontal
            ? new DoodleStroke([new(plot.X + zero, plot.Y), new(plot.X + zero, plot.Y + plot.H)], Pen - 1, DoodleInk.Soft)
            : new DoodleStroke([new(plot.X, plot.Y + plot.H - zero), new(plot.X + plot.W, plot.Y + plot.H - zero)], Pen - 1, DoodleInk.Soft));
        foreach (var index in sequence)
        {
            var label = spec.Labels[index];
            var ink = highlight.Contains(label) ? DoodleInk.Accent : DoodleInk.Ink;
            for (var s = 0; s < series.Count; s++)
            {
                if (index >= series[s].Values.Count || series[s].Values[index] is not { } value)
                {
                    continue;
                }

                var length = Scale((double)value) - zero;
                var offset = (band * 0.15) + (s * bar);
                DoodlePoint[] rect = horizontal
                    ? [new(plot.X + zero, plot.Y + (index * band) + offset), new(plot.X + zero + length, plot.Y + (index * band) + offset), new(plot.X + zero + length, plot.Y + (index * band) + offset + bar), new(plot.X + zero, plot.Y + (index * band) + offset + bar)]
                    : [new(plot.X + (index * band) + offset, plot.Y + plot.H - zero), new(plot.X + (index * band) + offset, plot.Y + plot.H - zero - length), new(plot.X + (index * band) + offset + bar, plot.Y + plot.H - zero - length), new(plot.X + (index * band) + offset + bar, plot.Y + plot.H - zero)];
                strokes.Add(new DoodleStroke(rect, Pen, ink) { Closed = true, Hatch = s == 0 });
                var text = ChartGeometry.Number((double)value);
                texts.Add(horizontal
                    ? new DoodleLabel(text, plot.X + zero + length + 10, plot.Y + (index * band) + offset + (bar * 0.7), labelSize * 0.85) { Ink = ink }
                    : new DoodleLabel(text, plot.X + (index * band) + offset + (bar / 2), plot.Y + plot.H - zero - length - 10, labelSize * 0.85) { Anchor = DoodleAnchor.Middle, Ink = ink });
            }

            texts.Add(horizontal
                ? new DoodleLabel(Cut(label, 18), plot.X - 14, plot.Y + (index * band) + (band * 0.6), labelSize) { Anchor = DoodleAnchor.End, Ink = ink }
                : new DoodleLabel(Cut(label, Math.Max(4, (int)(band / (labelSize * LetterWidth)))), plot.X + (index * band) + (band / 2), plot.Y + plot.H + labelSize + 8, labelSize) { Anchor = DoodleAnchor.Middle, Ink = ink });
        }
    }

    private static void Line(ChartSpec spec, DoodleBox box, HashSet<string> highlight, List<DoodleStroke> strokes, List<DoodleLabel> texts)
    {
        var values = spec.Series.SelectMany(item => item.Values).OfType<decimal>().Select(value => (double)value).ToList();
        var (min, max, _) = ChartGeometry.Ticks(Math.Min(0, values.DefaultIfEmpty(0).Min()), Math.Max(0, values.DefaultIfEmpty(1).Max()));
        var labelSize = Math.Clamp(box.H / 18, 18, 34);
        var plot = new DoodleBox(box.X + 20, box.Y + 20, box.W - 40, box.H - labelSize - 50);
        var count = Math.Max(2, spec.Labels.Count);
        double X(int index) => plot.X + (index * plot.W / (count - 1));
        double Y(double value) => plot.Y + plot.H - ((value - min) / Math.Max(1e-9, max - min) * plot.H);
        strokes.Add(new DoodleStroke([new(plot.X, plot.Y), new(plot.X, plot.Y + plot.H), new(plot.X + plot.W, plot.Y + plot.H)], Pen - 1, DoodleInk.Soft));
        for (var s = 0; s < Math.Min(3, spec.Series.Count); s++)
        {
            var points = spec.Series[s].Values.Select((value, index) => (value, index)).Where(entry => entry.value is not null && entry.index < count)
                .Select(entry => new DoodlePoint(X(entry.index), Y((double)entry.value!.Value))).ToList();
            if (points.Count >= 2)
            {
                strokes.Add(new DoodleStroke(points, Pen + 1, s == 0 ? DoodleInk.Accent : DoodleInk.Ink));
            }
        }

        var step = Math.Max(1, spec.Labels.Count / 8);
        for (var index = 0; index < spec.Labels.Count; index += step)
        {
            texts.Add(new DoodleLabel(Cut(spec.Labels[index], 10), X(index), plot.Y + plot.H + labelSize + 10, labelSize)
            {
                Anchor = DoodleAnchor.Middle,
                Ink = highlight.Contains(spec.Labels[index]) ? DoodleInk.Accent : DoodleInk.Ink,
            });
        }
    }

    private static void Pie(ChartSpec spec, DoodleBox box, List<int> sequence, HashSet<string> highlight, List<DoodleStroke> strokes, List<DoodleLabel> texts)
    {
        var values = spec.Series.FirstOrDefault()?.Values ?? [];
        var total = values.OfType<decimal>().Where(value => value > 0).Sum(value => (double)value);
        if (total <= 0)
        {
            return;
        }

        var labelSize = Math.Clamp(box.H / 18, 18, 32);
        var radius = (Math.Min(box.W * 0.6, box.H) / 2) - 30;
        var (cx, cy) = (box.X + (box.W * 0.35), box.Y + (box.H / 2));
        var starts = new double[values.Count];
        double angle = -Math.PI / 2;
        for (var i = 0; i < values.Count; i++)
        {
            starts[i] = angle;
            angle += values[i] is > 0 ? (double)values[i]!.Value / total * 2 * Math.PI : 0;
        }

        foreach (var index in sequence.Where(index => index < values.Count && values[index] is > 0))
        {
            var sweep = (double)values[index]!.Value / total * 2 * Math.PI;
            var steps = Math.Max(2, (int)(sweep / (Math.PI / 24)));
            var points = new List<DoodlePoint> { new(cx, cy) };
            points.AddRange(Enumerable.Range(0, steps + 1).Select(step => new DoodlePoint(cx + (radius * Math.Cos(starts[index] + (sweep * step / steps))), cy + (radius * Math.Sin(starts[index] + (sweep * step / steps))))));
            var label = spec.Labels.ElementAtOrDefault(index) ?? string.Empty;
            var ink = highlight.Contains(label) ? DoodleInk.Accent : DoodleInk.Ink;
            strokes.Add(new DoodleStroke(points, Pen, ink) { Closed = true, Hatch = ink == DoodleInk.Accent });
            var middle = starts[index] + (sweep / 2);
            texts.Add(new DoodleLabel($"{Cut(label, 14)} {Math.Round((double)values[index]!.Value / total * 100)}%", cx + ((radius + 24) * Math.Cos(middle)), cy + ((radius + 24) * Math.Sin(middle)), labelSize)
            {
                Anchor = Math.Cos(middle) >= 0 ? DoodleAnchor.Start : DoodleAnchor.End,
                Ink = ink,
            });
        }
    }

    // A reduced table: a grid of at most 5 rows and 4 columns, the header in accent.
    private static DoodleElement Table(string id, DeckTable table, DoodleBox box)
    {
        var columns = Math.Clamp(table.Header.Count, 1, 4);
        var rows = Math.Min(4, table.Rows.Count) + 1;
        var (cellW, cellH) = (box.W / columns, Math.Min(box.H / rows, 110));
        var size = Math.Clamp(cellH * 0.38, 18, 40);
        var strokes = new List<DoodleStroke>();
        for (var r = 0; r <= rows; r++)
        {
            strokes.Add(new DoodleStroke([new(box.X, box.Y + (r * cellH)), new(box.X + box.W, box.Y + (r * cellH))], Pen - 1, r == 1 ? DoodleInk.Ink : DoodleInk.Soft));
        }

        var labels = new List<DoodleLabel>();
        for (var r = 0; r < rows; r++)
        {
            var cells = r == 0 ? table.Header : table.Rows[r - 1];
            for (var c = 0; c < columns && c < cells.Count; c++)
            {
                labels.Add(new DoodleLabel(Cut(cells[c], Math.Max(4, (int)(cellW / (size * LetterWidth)) - 1)), box.X + (c * cellW) + 12, box.Y + (r * cellH) + (cellH * 0.65), size)
                {
                    Ink = r == 0 ? DoodleInk.Accent : DoodleInk.Ink,
                });
            }
        }

        return new DoodleElement(id, DoodleElementKind.Path, box) { Strokes = strokes, Labels = labels };
    }

    // Drafts: every other point of long strokes, no hatching.
    private static DoodleElement Simplify(DoodleElement element) => element with
    {
        Strokes = [.. element.Strokes.Select(stroke => stroke with
        {
            Hatch = false,
            Points = stroke.Points.Count <= 6 ? stroke.Points : [.. stroke.Points.Where((_, i) => i % 2 == 0 || i == stroke.Points.Count - 1)],
        })],
    };

    private static string Cut(string text, int length) => text.Length > length ? text[..Math.Max(1, length - 1)] + "…" : text;
}
