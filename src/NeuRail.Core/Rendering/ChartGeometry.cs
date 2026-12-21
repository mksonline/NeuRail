using System.Globalization;
using NeuRail.Core.Data;

namespace NeuRail.Core.Rendering;

/// <summary>
/// Lays a <see cref="ChartSpec"/> out as shapes on a 640 × 400 board (R2.13, R3.19, DEC-094): the one geometry every
/// emitter draws, the SVG preview (<see cref="ChartSvgWriter"/>) and the PDF writer, so a chart looks the same in both.
/// Coordinates grow right and down from the top left. Colours come from a fixed, colour-blind-checked palette of eight
/// hues on a white board.
/// </summary>
public static class ChartGeometry
{
    /// <summary>The board's width.</summary>
    public const int Width = 640;

    /// <summary>The board's height.</summary>
    public const int Height = 400;

    /// <summary>The series colours, in fixed order (never cycled; a chart has at most <see cref="ChartSpec.MaxSeries"/> series).</summary>
    public static IReadOnlyList<string> Palette { get; } = ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647"];

    /// <summary>The colour of titles.</summary>
    public const string Ink = "#191919";

    /// <summary>The colour of labels and numbers.</summary>
    public const string SecondaryInk = "#666666";

    /// <summary>The colour of grid lines.</summary>
    public const string Grid = "#e6e6e6";

    private const double Left = 64;
    private const double Right = 16;
    private const double Bottom = 64;

    /// <summary>Lays the chart out.</summary>
    /// <param name="spec">What to draw.</param>
    /// <returns>The drawing: its title and shapes in drawing order.</returns>
    public static ChartDrawing Layout(ChartSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var shapes = new List<ChartShape>();
        var top = 16.0;
        if (spec.Title.Length > 0)
        {
            top += 18;
            shapes.Add(new ChartText(Left, top, Cut(spec.Title, 80), Ink) { Size = 15, Bold = true });
        }

        var legend = spec.Kind == ChartKind.Pie ? spec.Labels.Take(ChartSpec.MaxSeries).ToList() : spec.Series.Count > 1 ? [.. spec.Series.Select(series => series.Name)] : [];
        if (legend.Count > 0)
        {
            top += 20;
            Legend(shapes, legend, top);
        }

        top += 16;
        if (spec.Kind == ChartKind.Pie)
        {
            Pie(shapes, spec, top);
        }
        else
        {
            Plot(shapes, spec, top);
        }

        return new ChartDrawing(spec.Title.Length > 0 ? spec.Title : "Chart", Width, Height, shapes);
    }

    /// <summary>A rounded range that holds zero and the values, with about five steps of 1, 2 or 5 times a power of ten.</summary>
    /// <param name="low">The smallest value.</param>
    /// <param name="high">The largest value.</param>
    /// <returns>The range's ends and its step.</returns>
    public static (double Min, double Max, double Step) Ticks(double low, double high)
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

    /// <summary>A number as an axis writes it: 12k, 3.4M, 1.25B.</summary>
    /// <param name="value">The number.</param>
    /// <returns>Its short form.</returns>
    public static string Number(double value)
    {
        var abs = Math.Abs(value);
        return abs >= 1e9 ? (value / 1e9).ToString("0.##", CultureInfo.InvariantCulture) + "B"
            : abs >= 1e6 ? (value / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M"
            : abs >= 1e4 ? (value / 1e3).ToString("0.##", CultureInfo.InvariantCulture) + "k"
            : value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static void Legend(List<ChartShape> shapes, IReadOnlyList<string> names, double y)
    {
        var x = Left;
        for (var i = 0; i < names.Count; i++)
        {
            var name = Cut(names[i], 18);
            shapes.Add(new ChartRect(x, y - 9, 10, 10, Palette[i]));
            shapes.Add(new ChartText(x + 14, y, name, SecondaryInk));
            x += 24 + (name.Length * 7.0);
        }
    }

    private static void Plot(List<ChartShape> shapes, ChartSpec spec, double top)
    {
        var bottom = Height - Bottom;
        var width = Width - Left - Right;
        var values = spec.Kind == ChartKind.Stacked ? StackTotals(spec) : spec.Series.SelectMany(series => series.Values).OfType<decimal>().Select(v => (double)v).ToList();
        var (min, max, step) = Ticks(values.DefaultIfEmpty(0).Min(), values.DefaultIfEmpty(0).Max());
        double Y(double value) => bottom - ((value - min) / (max - min) * (bottom - top));

        // Grid lines and the y axis' numbers, recessive.
        for (var tick = min; tick <= max + (step / 2); tick += step)
        {
            shapes.Add(new ChartLine(Left, Y(tick), Width - Right, Y(tick), Grid, 1));
            shapes.Add(new ChartText(Left - 8, Y(tick) + 4, Number(tick), SecondaryInk) { Anchor = ChartTextAnchor.End });
        }

        shapes.Add(new ChartText(Left, top - 6, Cut(spec.YLabel, 40), SecondaryInk));
        shapes.Add(new ChartText(Width - Right, Height - 8, Cut(spec.XLabel, 40), SecondaryInk) { Anchor = ChartTextAnchor.End });

        if (spec.Kind == ChartKind.Scatter)
        {
            Scatter(shapes, spec, Y, width);
            return;
        }

        var count = Math.Max(spec.Labels.Count, 1);
        var band = width / count;
        double Center(int i) => Left + (band * (i + 0.5));
        XLabels(shapes, spec.Labels, Center, bottom, band);
        switch (spec.Kind)
        {
            case ChartKind.Line:
                Lines(shapes, spec, Center, Y);
                break;
            case ChartKind.Stacked:
                Stacks(shapes, spec, Center, Y, band);
                break;
            default:
                Bars(shapes, spec, Center, Y, band);
                break;
        }
    }

    private static void Bars(List<ChartShape> shapes, ChartSpec spec, Func<int, double> center, Func<double, double> y, double band)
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
                    shapes.Add(new ChartRect(x + 1, y(Math.Max((double)value, 0)), Math.Max(bar - 2, 1), Math.Max(Math.Abs(y((double)value) - y(0)), 0), Palette[s]));
                }
            }
        }
    }

    // Positive values stack up from zero and negative ones down, each in series order.
    private static void Stacks(List<ChartShape> shapes, ChartSpec spec, Func<int, double> center, Func<double, double> y, double band)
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
                shapes.Add(new ChartRect(center(i) - (bar / 2), top + 1, bar, Math.Max(Math.Abs(y(from) - y(to)) - 2, 1), Palette[s]));
            }
        }
    }

    private static void Lines(List<ChartShape> shapes, ChartSpec spec, Func<int, double> center, Func<double, double> y)
    {
        var markers = spec.Labels.Count <= 50;
        for (var s = 0; s < spec.Series.Count; s++)
        {
            // An empty cell breaks the line rather than drawing it through zero.
            var points = new List<(double X, double Y)>();
            for (var i = 0; i <= spec.Labels.Count; i++)
            {
                if (i < spec.Labels.Count && spec.Series[s].Values[i] is { } value)
                {
                    points.Add((center(i), y((double)value)));
                    if (markers)
                    {
                        shapes.Add(new ChartCircle(center(i), y((double)value), 4, Palette[s]));
                    }

                    continue;
                }

                if (points.Count > 1)
                {
                    shapes.Add(new ChartPolyline([.. points], Palette[s], 2));
                }

                points.Clear();
            }
        }
    }

    private static void Scatter(List<ChartShape> shapes, ChartSpec spec, Func<double, double> y, double width)
    {
        var xs = spec.X!.OfType<decimal>().Select(v => (double)v).ToList();
        var (min, max, step) = Ticks(xs.DefaultIfEmpty(0).Min(), xs.DefaultIfEmpty(0).Max());
        double X(double value) => Left + ((value - min) / (max - min) * width);
        for (var tick = min; tick <= max + (step / 2); tick += step)
        {
            shapes.Add(new ChartText(X(tick), Height - Bottom + 18, Number(tick), SecondaryInk) { Anchor = ChartTextAnchor.Middle });
        }

        for (var s = 0; s < spec.Series.Count; s++)
        {
            for (var i = 0; i < spec.Labels.Count; i++)
            {
                if (spec.X![i] is { } x && spec.Series[s].Values[i] is { } value)
                {
                    shapes.Add(new ChartCircle(X((double)x), y((double)value), 4, Palette[s]) { Opacity = 0.85 });
                }
            }
        }
    }

    private static void Pie(List<ChartShape> shapes, ChartSpec spec, double top)
    {
        var values = spec.Series.Count == 0 ? [] : spec.Series[0].Values.Select(value => value is > 0 ? (double)value.Value : 0).ToList();
        var total = values.Sum();
        var radius = Math.Min(Width - Left - Right, Height - top - 24) / 2;
        var (cx, cy) = (Width / 2.0, top + radius);
        if (total <= 0)
        {
            shapes.Add(new ChartText(cx, cy, "No values above zero", SecondaryInk) { Anchor = ChartTextAnchor.Middle });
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
            shapes.Add(new ChartWedge(cx, cy, radius, angle, sweep, Palette[i]));
            if (sweep > 0.25)
            {
                var middle = angle + (sweep / 2);
                var percent = Math.Round(values[i] / total * 100).ToString(CultureInfo.InvariantCulture) + "%";
                shapes.Add(new ChartText(cx + (radius * 0.65 * Math.Cos(middle)), cy + (radius * 0.65 * Math.Sin(middle)) + 4, percent, i == 3 ? "#0b0b0b" : "#ffffff") { Anchor = ChartTextAnchor.Middle });
            }

            angle += sweep;
        }
    }

    private static void XLabels(List<ChartShape> shapes, IReadOnlyList<string> labels, Func<int, double> center, double bottom, double band)
    {
        // Every k-th label, so they don't collide; long ones are cut.
        var every = Math.Max(1, (int)Math.Ceiling(70 / Math.Max(band, 1)));
        for (var i = 0; i < labels.Count; i += every)
        {
            shapes.Add(new ChartText(center(i), bottom + 18, Cut(labels[i], 12), SecondaryInk) { Anchor = ChartTextAnchor.Middle });
        }
    }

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

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";
}

/// <summary>A chart laid out by <see cref="ChartGeometry"/>.</summary>
/// <param name="Title">The chart's title, or <c>Chart</c>, for an accessible name.</param>
/// <param name="Width">The board's width.</param>
/// <param name="Height">The board's height.</param>
/// <param name="Shapes">The shapes, in drawing order, on a white board.</param>
public sealed record ChartDrawing(string Title, double Width, double Height, IReadOnlyList<ChartShape> Shapes);

/// <summary>A shape of a <see cref="ChartDrawing"/>. The set is closed: emitters draw each kind.</summary>
public abstract record ChartShape
{
    private protected ChartShape()
    {
    }
}

/// <summary>A filled rectangle with corners rounded by 2.</summary>
/// <param name="X">Its left edge.</param>
/// <param name="Y">Its top edge.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height, never below 0.</param>
/// <param name="Fill">Its colour, as <c>#rrggbb</c>.</param>
public sealed record ChartRect(double X, double Y, double Width, double Height, string Fill) : ChartShape;

/// <summary>A straight line.</summary>
/// <param name="X1">Where it starts, across.</param>
/// <param name="Y1">Where it starts, down.</param>
/// <param name="X2">Where it ends, across.</param>
/// <param name="Y2">Where it ends, down.</param>
/// <param name="Stroke">Its colour.</param>
/// <param name="StrokeWidth">Its width.</param>
public sealed record ChartLine(double X1, double Y1, double X2, double Y2, string Stroke, double StrokeWidth) : ChartShape;

/// <summary>Where a text sits relative to its point.</summary>
public enum ChartTextAnchor
{
    /// <summary>The text starts at the point.</summary>
    Start,

    /// <summary>The text is centred on the point.</summary>
    Middle,

    /// <summary>The text ends at the point.</summary>
    End,
}

/// <summary>A line of text, its baseline at <see cref="Y"/>.</summary>
/// <param name="X">Its anchor point, across.</param>
/// <param name="Y">Its baseline.</param>
/// <param name="Text">The text, as the data gave it: emitters escape it.</param>
/// <param name="Fill">Its colour.</param>
public sealed record ChartText(double X, double Y, string Text, string Fill) : ChartShape
{
    /// <summary>Its size in board units; 12 by default.</summary>
    public double Size { get; init; } = 12;

    /// <summary>Whether it is bold.</summary>
    public bool Bold { get; init; }

    /// <summary>Where it sits relative to its point.</summary>
    public ChartTextAnchor Anchor { get; init; }
}

/// <summary>A filled circle with a white outline 2 wide, such as a marker.</summary>
/// <param name="Cx">Its centre, across.</param>
/// <param name="Cy">Its centre, down.</param>
/// <param name="Radius">Its radius.</param>
/// <param name="Fill">Its colour.</param>
public sealed record ChartCircle(double Cx, double Cy, double Radius, string Fill) : ChartShape
{
    /// <summary>The fill's opacity, from 0 to 1.</summary>
    public double Opacity { get; init; } = 1;
}

/// <summary>An open line through points, with round joins.</summary>
/// <param name="Points">The points, in order.</param>
/// <param name="Stroke">Its colour.</param>
/// <param name="StrokeWidth">Its width.</param>
public sealed record ChartPolyline(IReadOnlyList<(double X, double Y)> Points, string Stroke, double StrokeWidth) : ChartShape;

/// <summary>A pie slice with a white outline 2 wide; a sweep of a full turn is a whole disc.</summary>
/// <param name="Cx">The centre, across.</param>
/// <param name="Cy">The centre, down.</param>
/// <param name="Radius">The radius.</param>
/// <param name="Start">Where it starts, in radians, clockwise from the right (−π/2 is the top).</param>
/// <param name="Sweep">How far it goes, in radians, clockwise.</param>
/// <param name="Fill">Its colour.</param>
public sealed record ChartWedge(double Cx, double Cy, double Radius, double Start, double Sweep, string Fill) : ChartShape
{
    /// <summary>Whether it is a whole disc.</summary>
    public bool IsWhole => Sweep >= (2 * Math.PI) - 1e-9;
}
