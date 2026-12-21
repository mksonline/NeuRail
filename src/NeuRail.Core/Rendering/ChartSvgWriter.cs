using System.Globalization;
using System.Text;

namespace NeuRail.Core.Rendering;

/// <summary>
/// Writes a <see cref="ChartDrawing"/> as SVG (R2.13). Every piece of text goes through <see cref="Escape"/> and lands in
/// a text node; attributes hold only numbers and the drawing's fixed colours, so the SVG has no script, link, style sheet
/// or external reference.
/// </summary>
public static class ChartSvgWriter
{
    /// <summary>Writes the drawing.</summary>
    /// <param name="drawing">The laid-out chart.</param>
    /// <returns>An SVG document.</returns>
    public static string Write(ChartDrawing drawing)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        var svg = new StringBuilder();
        var (width, height) = (F(drawing.Width), F(drawing.Height));
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\" role=\"img\" font-family=\"system-ui, sans-serif\" font-size=\"12\">");
        svg.Append("<title>").Append(Escape(drawing.Title)).Append("</title>");
        svg.Append(CultureInfo.InvariantCulture, $"<rect width=\"{width}\" height=\"{height}\" fill=\"#ffffff\"/>");
        foreach (var shape in drawing.Shapes)
        {
            Shape(svg, shape);
        }

        return svg.Append("</svg>").ToString();
    }

    /// <summary>Escapes text for an SVG text node or attribute, leaving out characters XML can't hold.</summary>
    /// <param name="text">Any text.</param>
    /// <returns>The escaped text.</returns>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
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

    private static void Shape(StringBuilder svg, ChartShape shape)
    {
        switch (shape)
        {
            case ChartRect rect:
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(rect.X)}\" y=\"{F(rect.Y)}\" width=\"{F(rect.Width)}\" height=\"{F(Math.Max(rect.Height, 0))}\" rx=\"2\" fill=\"{rect.Fill}\"/>");
                break;
            case ChartLine line:
                svg.Append(CultureInfo.InvariantCulture, $"<line x1=\"{F(line.X1)}\" x2=\"{F(line.X2)}\" y1=\"{F(line.Y1)}\" y2=\"{F(line.Y2)}\" stroke=\"{line.Stroke}\" stroke-width=\"{F(line.StrokeWidth)}\"/>");
                break;
            case ChartText text:
                svg.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(text.X)}\" y=\"{F(text.Y)}\"");
                if (text.Size != 12)
                {
                    svg.Append(CultureInfo.InvariantCulture, $" font-size=\"{F(text.Size)}\"");
                }

                if (text.Bold)
                {
                    svg.Append(" font-weight=\"600\"");
                }

                if (text.Anchor != ChartTextAnchor.Start)
                {
                    svg.Append(" text-anchor=\"").Append(text.Anchor == ChartTextAnchor.End ? "end" : "middle").Append('"');
                }

                svg.Append(" fill=\"").Append(text.Fill).Append("\">").Append(Escape(text.Text)).Append("</text>");
                break;
            case ChartCircle circle:
                svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{F(circle.Cx)}\" cy=\"{F(circle.Cy)}\" r=\"{F(circle.Radius)}\" fill=\"{circle.Fill}\"");
                if (circle.Opacity < 1)
                {
                    svg.Append(CultureInfo.InvariantCulture, $" fill-opacity=\"{circle.Opacity}\"");
                }

                svg.Append(" stroke=\"#ffffff\" stroke-width=\"2\"/>");
                break;
            case ChartPolyline polyline:
                svg.Append("<polyline points=\"").AppendJoin(' ', polyline.Points.Select(point => $"{F(point.X)},{F(point.Y)}"))
                    .Append(CultureInfo.InvariantCulture, $"\" fill=\"none\" stroke=\"{polyline.Stroke}\" stroke-width=\"{F(polyline.StrokeWidth)}\" stroke-linejoin=\"round\"/>");
                break;
            case ChartWedge wedge:
                svg.Append("<path d=\"").Append(Path(wedge)).Append("\" fill=\"").Append(wedge.Fill).Append("\" stroke=\"#ffffff\" stroke-width=\"2\"/>");
                break;
        }
    }

    private static string Path(ChartWedge wedge)
    {
        var (cx, cy, radius) = (wedge.Cx, wedge.Cy, wedge.Radius);
        if (wedge.IsWhole)
        {
            return $"M {F(cx - radius)} {F(cy)} A {F(radius)} {F(radius)} 0 1 1 {F(cx + radius)} {F(cy)} A {F(radius)} {F(radius)} 0 1 1 {F(cx - radius)} {F(cy)} Z";
        }

        var (x1, y1) = (cx + (radius * Math.Cos(wedge.Start)), cy + (radius * Math.Sin(wedge.Start)));
        var (x2, y2) = (cx + (radius * Math.Cos(wedge.Start + wedge.Sweep)), cy + (radius * Math.Sin(wedge.Start + wedge.Sweep)));
        return $"M {F(cx)} {F(cy)} L {F(x1)} {F(y1)} A {F(radius)} {F(radius)} 0 {(wedge.Sweep > Math.PI ? 1 : 0)} 1 {F(x2)} {F(y2)} Z";
    }

    private static string F(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
