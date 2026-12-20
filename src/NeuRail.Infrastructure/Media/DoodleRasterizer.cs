using System.Globalization;

namespace NeuRail.Infrastructure.Media;

/// <summary>An opaque or translucent colour.</summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
/// <param name="A">Opacity, 0–1.</param>
public readonly record struct RgbaColor(byte R, byte G, byte B, double A = 1)
{
    /// <summary>The board's white.</summary>
    public static RgbaColor White { get; } = new(255, 255, 255);

    /// <summary>Reads <c>#RRGGBB</c>, or gives the fallback.</summary>
    /// <param name="hex">The colour.</param>
    /// <param name="fallback">The colour when it doesn't read.</param>
    /// <returns>The colour.</returns>
    public static RgbaColor Parse(string? hex, RgbaColor fallback) =>
        hex is { Length: 7 } && hex[0] == '#' && int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? new RgbaColor((byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : fallback;
}

/// <summary>
/// A pure .NET rasterizer for Doodle Video's frames (M13.2b; no package, DEC-097): an RGBA canvas, anti-aliased scanline
/// filling of polygons with the non-zero winding rule (4 sub-scanlines, exact horizontal coverage), strokes made into
/// polygons with round joins and caps, a diagonal hatch, and pictures blended in with an opacity. All drawing is clipped
/// to the canvas.
/// </summary>
public sealed class DoodleRasterizer
{
    private const int SubScanlines = 4;
    private const int HatchSpacing = 14;
    private const int HatchWidth = 3;

    private readonly float[] _coverage;

    /// <summary>A canvas of a size, white.</summary>
    /// <param name="width">Pixels across.</param>
    /// <param name="height">Pixels down.</param>
    public DoodleRasterizer(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        Width = width;
        Height = height;
        Pixels = new byte[checked(width * height * 4)];
        _coverage = new float[width + 2];
        Clear(RgbaColor.White);
    }

    /// <summary>Pixels across.</summary>
    public int Width { get; }

    /// <summary>Pixels down.</summary>
    public int Height { get; }

    /// <summary>The pixels, RGBA, row by row.</summary>
    public byte[] Pixels { get; }

    /// <summary>Fills the canvas with one colour.</summary>
    /// <param name="color">The colour.</param>
    public void Clear(RgbaColor color)
    {
        var span = Pixels.AsSpan();
        for (var index = 0; index < span.Length; index += 4)
        {
            span[index] = color.R;
            span[index + 1] = color.G;
            span[index + 2] = color.B;
            span[index + 3] = 255;
        }
    }

    /// <summary>Copies another canvas of the same size into this one.</summary>
    /// <param name="source">The canvas to copy.</param>
    public void CopyFrom(DoodleRasterizer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Pixels.AsSpan().CopyTo(Pixels);
    }

    /// <summary>Fills polygons together with the non-zero winding rule.</summary>
    /// <param name="contours">Closed contours in pixels; overlaps don't darken.</param>
    /// <param name="color">The colour.</param>
    /// <param name="hatch">Whether to fill only diagonal stripes.</param>
    public void Fill(IReadOnlyList<IReadOnlyList<(double X, double Y)>> contours, RgbaColor color, bool hatch = false)
    {
        ArgumentNullException.ThrowIfNull(contours);
        var edges = Edges(contours, out var top, out var bottom);
        if (edges.Count == 0)
        {
            return;
        }

        // Edges sorted by their top; an active list keeps each sub-scanline to the edges that cross it.
        edges.Sort(static (a, b) => a.Y0.CompareTo(b.Y0));
        var first = Math.Max(0, (int)Math.Floor(top));
        var last = Math.Min(Height - 1, (int)Math.Ceiling(bottom));
        var next = 0;
        var active = new List<(double X0, double Y0, double Y1, double Slope, int Winding)>(32);
        var crossings = new List<(double X, int Winding)>(32);
        for (var row = first; row <= last; row++)
        {
            Array.Clear(_coverage);
            var minX = Width;
            var maxX = -1;
            for (var sub = 0; sub < SubScanlines; sub++)
            {
                var y = row + ((sub + 0.5) / SubScanlines);
                while (next < edges.Count && edges[next].Y0 <= y)
                {
                    active.Add(edges[next++]);
                }

                active.RemoveAll(edge => edge.Y1 <= y);
                crossings.Clear();
                foreach (var edge in active)
                {
                    if (y >= edge.Y0)
                    {
                        crossings.Add((edge.X0 + ((y - edge.Y0) * edge.Slope), edge.Winding));
                    }
                }

                if (crossings.Count < 2)
                {
                    continue;
                }

                crossings.Sort(static (a, b) => a.X.CompareTo(b.X));
                var winding = 0;
                for (var index = 0; index < crossings.Count - 1; index++)
                {
                    winding += crossings[index].Winding;
                    if (winding != 0)
                    {
                        Span(crossings[index].X, crossings[index + 1].X, ref minX, ref maxX);
                    }
                }
            }

            if (maxX >= minX)
            {
                BlendRow(row, minX, maxX, color, hatch);
            }
        }
    }

    /// <summary>Draws a polyline with a width, round joins and caps.</summary>
    /// <param name="points">The points, in pixels.</param>
    /// <param name="width">The width, in pixels.</param>
    /// <param name="color">The colour.</param>
    /// <param name="closed">Whether the last point joins the first.</param>
    public void Stroke(IReadOnlyList<(double X, double Y)> points, double width, RgbaColor color, bool closed = false)
    {
        ArgumentNullException.ThrowIfNull(points);
        Fill(StrokeOutline(points, width, closed), color);
    }

    /// <summary>The polygons that cover a stroke: a quad per segment and a disc per point, all counter-clockwise.</summary>
    /// <param name="points">The points.</param>
    /// <param name="width">The width.</param>
    /// <param name="closed">Whether the last point joins the first.</param>
    /// <returns>The polygons.</returns>
    public static IReadOnlyList<IReadOnlyList<(double X, double Y)>> StrokeOutline(IReadOnlyList<(double X, double Y)> points, double width, bool closed)
    {
        ArgumentNullException.ThrowIfNull(points);
        var half = Math.Max(0.5, width / 2);
        var shapes = new List<IReadOnlyList<(double X, double Y)>>(points.Count * 2);
        var sides = half < 3 ? 8 : 12;
        for (var index = 0; index < points.Count; index++)
        {
            shapes.Add(Disc(points[index], half, sides));
            var next = index + 1 < points.Count ? points[index + 1] : closed && points.Count > 2 ? points[0] : ((double X, double Y)?)null;
            if (next is not { } to)
            {
                continue;
            }

            var from = points[index];
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length < 1e-6)
            {
                continue;
            }

            var nx = -dy / length * half;
            var ny = dx / length * half;
            shapes.Add(CounterClockwise([(from.X + nx, from.Y + ny), (to.X + nx, to.Y + ny), (to.X - nx, to.Y - ny), (from.X - nx, from.Y - ny)]));
        }

        return shapes;
    }

    /// <summary>Blends a picture into a box, scaled with bilinear sampling.</summary>
    /// <param name="rgba">The picture's pixels.</param>
    /// <param name="pictureWidth">Its width.</param>
    /// <param name="pictureHeight">Its height.</param>
    /// <param name="x">The box's left, in pixels.</param>
    /// <param name="y">The box's top.</param>
    /// <param name="width">The box's width.</param>
    /// <param name="height">The box's height.</param>
    /// <param name="opacity">0–1.</param>
    public void DrawPicture(ReadOnlySpan<byte> rgba, int pictureWidth, int pictureHeight, double x, double y, double width, double height, double opacity)
    {
        if (pictureWidth < 1 || pictureHeight < 1 || rgba.Length < pictureWidth * pictureHeight * 4 || width < 1 || height < 1 || opacity <= 0)
        {
            return;
        }

        var left = Math.Max(0, (int)Math.Floor(x));
        var right = Math.Min(Width - 1, (int)Math.Ceiling(x + width) - 1);
        var top = Math.Max(0, (int)Math.Floor(y));
        var bottom = Math.Min(Height - 1, (int)Math.Ceiling(y + height) - 1);
        Span<double> color = stackalloc double[4];
        for (var row = top; row <= bottom; row++)
        {
            var v = Math.Clamp((((row + 0.5) - y) / height * pictureHeight) - 0.5, 0, pictureHeight - 1);
            var y0 = (int)v;
            var y1 = Math.Min(y0 + 1, pictureHeight - 1);
            var fy = v - y0;
            for (var column = left; column <= right; column++)
            {
                var u = Math.Clamp((((column + 0.5) - x) / width * pictureWidth) - 0.5, 0, pictureWidth - 1);
                var x0 = (int)u;
                var x1 = Math.Min(x0 + 1, pictureWidth - 1);
                var fx = u - x0;
                for (var channel = 0; channel < 4; channel++)
                {
                    var a = (rgba[(((y0 * pictureWidth) + x0) * 4) + channel] * (1 - fx)) + (rgba[(((y0 * pictureWidth) + x1) * 4) + channel] * fx);
                    var b = (rgba[(((y1 * pictureWidth) + x0) * 4) + channel] * (1 - fx)) + (rgba[(((y1 * pictureWidth) + x1) * 4) + channel] * fx);
                    color[channel] = (a * (1 - fy)) + (b * fy);
                }

                Blend((((row * Width) + column) * 4), (byte)color[0], (byte)color[1], (byte)color[2], color[3] / 255 * opacity);
            }
        }
    }

    private static List<(double X0, double Y0, double Y1, double Slope, int Winding)> Edges(IReadOnlyList<IReadOnlyList<(double X, double Y)>> contours, out double top, out double bottom)
    {
        var edges = new List<(double X0, double Y0, double Y1, double Slope, int Winding)>();
        top = double.MaxValue;
        bottom = double.MinValue;
        foreach (var contour in contours)
        {
            for (var index = 0; index < contour.Count; index++)
            {
                var a = contour[index];
                var b = contour[(index + 1) % contour.Count];
                if (!double.IsFinite(a.X) || !double.IsFinite(a.Y) || !double.IsFinite(b.X) || !double.IsFinite(b.Y) || a.Y == b.Y)
                {
                    continue;
                }

                var winding = a.Y < b.Y ? 1 : -1;
                var (upper, lower) = a.Y < b.Y ? (a, b) : (b, a);
                edges.Add((upper.X, upper.Y, lower.Y, (lower.X - upper.X) / (lower.Y - upper.Y), winding));
                top = Math.Min(top, upper.Y);
                bottom = Math.Max(bottom, lower.Y);
            }
        }

        return edges;
    }

    // Adds one sub-scanline's span [from, to) to the row's coverage, with partial pixels at both ends.
    private void Span(double from, double to, ref int minX, ref int maxX)
    {
        from = Math.Clamp(from, 0, Width);
        to = Math.Clamp(to, 0, Width);
        if (to <= from)
        {
            return;
        }

        const float share = 1f / SubScanlines;
        var start = (int)from;
        var end = (int)to;
        if (start == end)
        {
            _coverage[start] += (float)(to - from) * share;
        }
        else
        {
            _coverage[start] += (float)(start + 1 - from) * share;
            for (var pixel = start + 1; pixel < end; pixel++)
            {
                _coverage[pixel] += share;
            }

            if (end < Width)
            {
                _coverage[end] += (float)(to - end) * share;
            }
        }

        minX = Math.Min(minX, start);
        maxX = Math.Max(maxX, Math.Min(end, Width - 1));
    }

    private void BlendRow(int row, int minX, int maxX, RgbaColor color, bool hatch)
    {
        for (var column = minX; column <= maxX; column++)
        {
            var coverage = Math.Min(1f, _coverage[column]);
            if (coverage <= 0.002f || (hatch && ((column + row) % HatchSpacing) >= HatchWidth))
            {
                continue;
            }

            Blend(((row * Width) + column) * 4, color.R, color.G, color.B, coverage * color.A);
        }
    }

    private void Blend(int offset, byte r, byte g, byte b, double alpha)
    {
        if (alpha >= 0.999)
        {
            Pixels[offset] = r;
            Pixels[offset + 1] = g;
            Pixels[offset + 2] = b;
            return;
        }

        Pixels[offset] = (byte)((Pixels[offset] * (1 - alpha)) + (r * alpha) + 0.5);
        Pixels[offset + 1] = (byte)((Pixels[offset + 1] * (1 - alpha)) + (g * alpha) + 0.5);
        Pixels[offset + 2] = (byte)((Pixels[offset + 2] * (1 - alpha)) + (b * alpha) + 0.5);
    }

    private static (double X, double Y)[] Disc((double X, double Y) center, double radius, int sides)
    {
        var points = new (double X, double Y)[sides];
        for (var index = 0; index < sides; index++)
        {
            var angle = 2 * Math.PI * index / sides;
            points[index] = (center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle)));
        }

        return points;
    }

    private static (double X, double Y)[] CounterClockwise((double X, double Y)[] polygon)
    {
        double area = 0;
        for (var index = 0; index < polygon.Length; index++)
        {
            var a = polygon[index];
            var b = polygon[(index + 1) % polygon.Length];
            area += (a.X * b.Y) - (b.X * a.Y);
        }

        if (area < 0)
        {
            Array.Reverse(polygon);
        }

        return polygon;
    }
}
