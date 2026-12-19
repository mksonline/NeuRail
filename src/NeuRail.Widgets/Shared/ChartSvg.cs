using System.Globalization;
using System.Text;
using NeuRail.Core.Data;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Draws a <see cref="ChartSpec"/> as SVG (R2.13). Every piece of text from the data goes through <see cref="Escape"/>
/// and lands in a text node; attributes hold only numbers and the fixed palette, so the drawing has no script, link,
/// style sheet or external reference. The palette is a fixed, colour-blind-checked order of eight hues on a white plot,
/// so the image reads the same in a light or dark page.
/// </summary>
internal static class ChartSvg
{
    /// <summary>The drawing's width.</summary>
    public const int Width = 640;

    /// <summary>The drawing's height.</summary>
    public const int Height = 400;

    /// <summary>The longest label drawn; longer ones are cut with an ellipsis.</summary>
    public const int MaxLabelLength = 24;

    /// <summary>The series colours, in fixed order (never cycled; a chart has at most <see cref="ChartSpec.MaxSeries"/> series).</summary>
    public static readonly IReadOnlyList<string> Palette = ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647"];

    private const string Ink = "#191919";
    private const string SecondaryInk = "#666666";
    private const string Grid = "#e6e6e6";
    private const double Left = 64;
    private const double Right = 16;
    private const double Bottom = 64;

    /// <summary>Draws the chart.</summary>
    /// <param name="spec">What to draw.</param>
    /// <returns>An SVG document.</returns>
    public static string Draw(ChartSpec spec)
    {
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Width}\" height=\"{Height}\" viewBox=\"0 0 {Width} {Height}\" role=\"img\" font-family=\"system-ui, sans-serif\" font-size=\"12\">");
        svg.Append("<title>").Append(Escape(spec.Title.Length > 0 ? spec.Title : "Chart")).Append("</title>");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"{Width}\" height=\"{Height}\" fill=\"#ffffff\"/>");
        var top = 16.0;
        if (spec.Title.Length > 0)
        {
            top += 18;
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{Left}\" y=\"{top}\" font-size=\"15\" font-weight=\"600\" fill=\"{Ink}\">").Append(Escape(Cut(spec.Title, 80))).Append("</text>");
        }

        var legend = spec.Kind == ChartKind.Pie ? spec.Labels.Take(ChartSpec.MaxSeries).ToList() : spec.Series.Count > 1 ? [.. spec.Series.Select(series => series.Name)] : [];
        if (legend.Count > 0)
        {
            top += 20;
            Legend(svg, legend, top);
        }

        top += 16;
        if (spec.Kind == ChartKind.Pie)
        {
            Pie(svg, spec, top);
        }
        else
        {
            Plot(svg, spec, top);
        }

        return svg.Append("</svg>").ToString();
    }

    /// <summary>Escapes text for an SVG text node or attribute, leaving out characters XML can't hold.</summary>
    /// <param name="text">Any text.</param>
    /// <returns>The escaped text.</returns>
    public static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);

        // Runes: a broken surrogate pair becomes U+FFFD; control characters (but tab and line ends, as a space) are left out.
        foreach (var rune in text.EnumerateRunes())
        {
            _ = rune.Value switch
            {
                '&' => escaped.Append("&amp;"),
                '<' => escaped.Append("&lt;"),
                '>' => escaped.Append("&gt;"),
                '"' => escaped.Append("&quot;"),
                '\'' => escaped.Append("&#39;"),
                '\t' or '\n' or '\r' => escaped.Append(' '),
                < ' ' or 0xFFFE or 0xFFFF => escaped,
                _ => escaped.Append(rune.ToString()),
            };
        }

        return escaped.ToString();
    }

    private static void Legend(StringBuilder svg, IReadOnlyList<string> names, double y)
    {
        var x = Left;
        for (var i = 0; i < names.Count; i++)
        {
            var name = Cut(names[i], 18);
            svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"{y - 9}\" width=\"10\" height=\"10\" rx=\"2\" fill=\"{Palette[i]}\"/>");
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{x + 14}\" y=\"{y}\" fill=\"{SecondaryInk}\">").Append(Escape(name)).Append("</text>");
            x += 24 + (name.Length * 7.0);
        }
    }

    private static void Plot(StringBuilder svg, ChartSpec spec, double top)
    {
        var bottom = Height - Bottom;
        var width = Width - Left - Right;
        var values = spec.Kind == ChartKind.Stacked ? StackTotals(spec) : spec.Series.SelectMany(series => series.Values).OfType<decimal>().Select(v => (double)v).ToList();
        var (min, max, step) = Ticks(values.DefaultIfEmpty(0).Min(), values.DefaultIfEmpty(0).Max());
        double Y(double value) => bottom - ((value - min) / (max - min) * (bottom - top));

        // Grid lines and the y axis' numbers, recessive.
        for (var tick = min; tick <= max + (step / 2); tick += step)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<line x1=\"{Left}\" x2=\"{Width - Right}\" y1=\"{F(Y(tick))}\" y2=\"{F(Y(tick))}\" stroke=\"{Grid}\" stroke-width=\"1\"/>");
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{Left - 8}\" y=\"{F(Y(tick) + 4)}\" text-anchor=\"end\" fill=\"{SecondaryInk}\">").Append(Number(tick)).Append("</text>");
        }

        svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{Left}\" y=\"{F(top - 6)}\" fill=\"{SecondaryInk}\">").Append(Escape(Cut(spec.YLabel, 40))).Append("</text>");
        svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{Width - Right}\" y=\"{Height - 8}\" text-anchor=\"end\" fill=\"{SecondaryInk}\">").Append(Escape(Cut(spec.XLabel, 40))).Append("</text>");

        if (spec.Kind == ChartKind.Scatter)
        {
            Scatter(svg, spec, Y, width);
            return;
        }

        var count = Math.Max(spec.Labels.Count, 1);
        var band = width / count;
        double Center(int i) => Left + (band * (i + 0.5));
        XLabels(svg, spec.Labels, Center, bottom, band);
        switch (spec.Kind)
        {
            case ChartKind.Line:
                Lines(svg, spec, Center, Y);
                break;
            case ChartKind.Stacked:
                Stacks(svg, spec, Center, Y, band);
                break;
            default:
                Bars(svg, spec, Center, Y, band);
                break;
        }
    }

    private static void Bars(StringBuilder svg, ChartSpec spec, Func<int, double> center, Func<double, double> y, double band)
    {
        var group = band * 0.8;
        var bar = Math.Max(group / spec.Series.Count, 1);
        for (var s = 0; s < spec.Series.Count; s++)
        {
            for (var i = 0; i < spec.Labels.Count; i++)
            {
                if (spec.Series[s].Values[i] is { } value)
                {
                    var x = center(i) - (group / 2) + (bar * s);
                    Rect(svg, x + 1, y(Math.Max((double)value, 0)), Math.Max(bar - 2, 1), Math.Abs(y((double)value) - y(0)), Palette[s]);
                }
            }
        }
    }

    // Positive values stack up from zero and negative ones down, each in series order.
    private static void Stacks(StringBuilder svg, ChartSpec spec, Func<int, double> center, Func<double, double> y, double band)
    {
        var bar = Math.Max(band * 0.6, 1);
        for (var i = 0; i < spec.Labels.Count; i++)
        {
            double up = 0, down = 0;
            for (var s = 0; s < spec.Series.Count; s++)
            {
                if (spec.Series[s].Values[i] is not { } value || value == 0)
                {
                    continue;
                }

                var from = value > 0 ? up : down;
                var to = from + (double)value;
                (up, down) = value > 0 ? (to, down) : (up, to);
                var top = y(Math.Max(from, to));
                Rect(svg, center(i) - (bar / 2), top + 1, bar, Math.Max(Math.Abs(y(from) - y(to)) - 2, 1), Palette[s]);
            }
        }
    }

    private static void Lines(StringBuilder svg, ChartSpec spec, Func<int, double> center, Func<double, double> y)
    {
        var markers = spec.Labels.Count <= 50;
        for (var s = 0; s < spec.Series.Count; s++)
        {
            // An empty cell breaks the line rather than drawing it through zero.
            var points = new List<string>();
            for (var i = 0; i <= spec.Labels.Count; i++)
            {
                if (i < spec.Labels.Count && spec.Series[s].Values[i] is { } value)
                {
                    points.Add($"{F(center(i))},{F(y((double)value))}");
                    if (markers)
                    {
                        svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{F(center(i))}\" cy=\"{F(y((double)value))}\" r=\"4\" fill=\"{Palette[s]}\" stroke=\"#ffffff\" stroke-width=\"2\"/>");
                    }

                    continue;
                }

                if (points.Count > 1)
                {
                    svg.Append(CultureInfo.InvariantCulture, $"<polyline points=\"{string.Join(' ', points)}\" fill=\"none\" stroke=\"{Palette[s]}\" stroke-width=\"2\" stroke-linejoin=\"round\"/>");
                }

                points.Clear();
            }
        }
    }

    private static void Scatter(StringBuilder svg, ChartSpec spec, Func<double, double> y, double width)
    {
        var xs = spec.X!.OfType<decimal>().Select(v => (double)v).ToList();
        var (min, max, step) = Ticks(xs.DefaultIfEmpty(0).Min(), xs.DefaultIfEmpty(0).Max());
        double X(double value) => Left + ((value - min) / (max - min) * width);
        for (var tick = min; tick <= max + (step / 2); tick += step)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(X(tick))}\" y=\"{Height - Bottom + 18}\" text-anchor=\"middle\" fill=\"{SecondaryInk}\">").Append(Number(tick)).Append("</text>");
        }

        for (var s = 0; s < spec.Series.Count; s++)
        {
            for (var i = 0; i < spec.Labels.Count; i++)
            {
                if (spec.X![i] is { } x && spec.Series[s].Values[i] is { } value)
                {
                    svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{F(X((double)x))}\" cy=\"{F(y((double)value))}\" r=\"4\" fill=\"{Palette[s]}\" fill-opacity=\"0.85\" stroke=\"#ffffff\" stroke-width=\"2\"/>");
                }
            }
        }
    }

    private static void Pie(StringBuilder svg, ChartSpec spec, double top)
    {
        var values = spec.Series.Count == 0 ? [] : spec.Series[0].Values.Select(value => value is > 0 ? (double)value.Value : 0).ToList();
        var total = values.Sum();
        var radius = Math.Min(Width - Left - Right, Height - top - 24) / 2;
        var (cx, cy) = (Width / 2.0, top + radius);
        if (total <= 0)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(cx)}\" y=\"{F(cy)}\" text-anchor=\"middle\" fill=\"{SecondaryInk}\">No values above zero</text>");
            return;
        }

        var angle = -Math.PI / 2;
        for (var i = 0; i < values.Count && i < ChartSpec.MaxSeries; i++)
        {
            if (values[i] <= 0)
            {
                continue;
            }

            var sweep = values[i] / total * 2 * Math.PI;
            var (x1, y1) = (cx + (radius * Math.Cos(angle)), cy + (radius * Math.Sin(angle)));
            var (x2, y2) = (cx + (radius * Math.Cos(angle + sweep)), cy + (radius * Math.Sin(angle + sweep)));
            var path = sweep >= (2 * Math.PI) - 1e-9
                ? $"M {F(cx - radius)} {F(cy)} A {F(radius)} {F(radius)} 0 1 1 {F(cx + radius)} {F(cy)} A {F(radius)} {F(radius)} 0 1 1 {F(cx - radius)} {F(cy)} Z"
                : $"M {F(cx)} {F(cy)} L {F(x1)} {F(y1)} A {F(radius)} {F(radius)} 0 {(sweep > Math.PI ? 1 : 0)} 1 {F(x2)} {F(y2)} Z";
            svg.Append(CultureInfo.InvariantCulture, $"<path d=\"{path}\" fill=\"{Palette[i]}\" stroke=\"#ffffff\" stroke-width=\"2\"/>");
            if (sweep > 0.25)
            {
                var middle = angle + (sweep / 2);
                svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(cx + (radius * 0.65 * Math.Cos(middle)))}\" y=\"{F(cy + (radius * 0.65 * Math.Sin(middle)) + 4)}\" text-anchor=\"middle\" fill=\"{(i == 3 ? "#0b0b0b" : "#ffffff")}\">")
                    .Append(Math.Round(values[i] / total * 100).ToString(CultureInfo.InvariantCulture)).Append("%</text>");
            }

            angle += sweep;
        }
    }

    private static void XLabels(StringBuilder svg, IReadOnlyList<string> labels, Func<int, double> center, double bottom, double band)
    {
        // Every k-th label, so they don't collide; long ones are cut.
        var every = Math.Max(1, (int)Math.Ceiling(70 / Math.Max(band, 1)));
        for (var i = 0; i < labels.Count; i += every)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(center(i))}\" y=\"{F(bottom + 18)}\" text-anchor=\"middle\" fill=\"{SecondaryInk}\">").Append(Escape(Cut(labels[i], 12))).Append("</text>");
        }
    }

    private static void Rect(StringBuilder svg, double x, double y, double width, double height, string fill) =>
        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(x)}\" y=\"{F(y)}\" width=\"{F(width)}\" height=\"{F(Math.Max(height, 0))}\" rx=\"2\" fill=\"{fill}\"/>");

    private static List<double> StackTotals(ChartSpec spec)
    {
        var totals = new List<double> { 0 };
        for (var i = 0; i < spec.Labels.Count; i++)
        {
            totals.Add(spec.Series.Sum(series => series.Values[i] is > 0 ? (double)series.Values[i]!.Value : 0));
            totals.Add(spec.Series.Sum(series => series.Values[i] is < 0 ? (double)series.Values[i]!.Value : 0));
        }

        return totals;
    }

    /// <summary>A rounded range that holds zero and the values, with about five steps of 1, 2 or 5 times a power of ten.</summary>
    internal static (double Min, double Max, double Step) Ticks(double low, double high)
    {
        low = Math.Min(low, 0);
        high = Math.Max(high, 0);
        if (high - low < 1e-12)
        {
            high = low + 1;
        }

        var raw = (high - low) / 5;
        var power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = power * (raw / power <= 1 ? 1 : raw / power <= 2 ? 2 : raw / power <= 5 ? 5 : 10);
        return (Math.Floor(low / step) * step, Math.Ceiling(high / step) * step, step);
    }

    private static string Number(double value)
    {
        var abs = Math.Abs(value);
        return abs >= 1e9 ? (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B"
            : abs >= 1e6 ? (value / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M"
            : abs >= 1e4 ? (value / 1e3).ToString("0.##", CultureInfo.InvariantCulture) + "k"
            : value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    private static string F(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
