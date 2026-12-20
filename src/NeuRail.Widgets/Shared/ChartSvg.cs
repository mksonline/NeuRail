using NeuRail.Core.Data;
using NeuRail.Core.Rendering;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Draws a <see cref="ChartSpec"/> as SVG (R2.13): the chart's geometry (<see cref="ChartGeometry"/>, shared with the PDF
/// writer since M12.2) written by <see cref="ChartSvgWriter"/>, which escapes every text and puts only numbers and the
/// fixed palette in attributes, so the drawing has no script, link, style sheet or external reference.
/// </summary>
internal static class ChartSvg
{
    /// <summary>The series colours, in fixed order.</summary>
    public static IReadOnlyList<string> Palette => ChartGeometry.Palette;

    /// <summary>Draws the chart.</summary>
    /// <param name="spec">What to draw.</param>
    /// <returns>An SVG document.</returns>
    public static string Draw(ChartSpec spec) => ChartSvgWriter.Write(ChartGeometry.Layout(spec));

    /// <summary>A rounded range that holds zero and the values (<see cref="ChartGeometry.Ticks"/>).</summary>
    internal static (double Min, double Max, double Step) Ticks(double low, double high) => ChartGeometry.Ticks(low, high);
}
