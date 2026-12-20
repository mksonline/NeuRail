namespace NeuRail.Infrastructure.Media;

/// <summary>
/// The hand that draws in a final video (M13.2b): a marker pen held by a simple hand, drawn in code (no image asset),
/// with the pen's tip at the point being drawn. Drafts show a pen dot instead.
/// </summary>
public static class HandSprite
{
    private static readonly RgbaColor Skin = new(241, 201, 165);
    private static readonly RgbaColor SkinLine = new(150, 110, 85);
    private static readonly RgbaColor Pen = new(45, 51, 59);
    private static readonly RgbaColor PenCap = new(110, 118, 129);

    // In board pixels at 1080p, the tip at (0, 0), the pen leaning to the lower right.
    private static readonly (double X, double Y)[] PenBody = [(4, 6), (26, -4), (190, 150), (168, 172)];
    private static readonly (double X, double Y)[] PenTip = [(0, 0), (26, -4), (4, 6)];
    private static readonly (double X, double Y)[] Band = [(120, 86), (142, 76), (160, 92), (138, 104)];
    private static readonly (double X, double Y)[] Hand =
    [
        (96, 70), (122, 52), (150, 58), (186, 82), (232, 104), (262, 140), (268, 190), (240, 236), (186, 250), (140, 232), (112, 196), (100, 150), (86, 112),
    ];

    /// <summary>Draws the hand with its pen tip at a point.</summary>
    /// <param name="canvas">The frame.</param>
    /// <param name="x">The tip's x, in pixels.</param>
    /// <param name="y">The tip's y.</param>
    /// <param name="scale">Frame pixels per 1080p pixel.</param>
    /// <param name="ink">The pen's ink, for its tip.</param>
    public static void Draw(DoodleRasterizer canvas, double x, double y, double scale, RgbaColor ink)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        (double X, double Y)[] Place((double X, double Y)[] shape) => [.. shape.Select(point => (x + (point.X * scale), y + (point.Y * scale)))];

        canvas.Fill([Place(PenBody)], Pen);
        canvas.Fill([Place(PenTip)], ink);
        canvas.Fill([Place(Band)], PenCap);
        canvas.Fill([Place(Hand)], Skin);
        canvas.Stroke(Place(Hand), Math.Max(1, 3 * scale), SkinLine, closed: true);
    }

    /// <summary>Draws the draft's pen dot at a point.</summary>
    /// <param name="canvas">The frame.</param>
    /// <param name="x">The x, in pixels.</param>
    /// <param name="y">The y.</param>
    /// <param name="scale">Frame pixels per 1080p pixel.</param>
    /// <param name="ink">The dot's colour.</param>
    public static void Dot(DoodleRasterizer canvas, double x, double y, double scale, RgbaColor ink)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        canvas.Stroke([(x, y)], Math.Max(4, 14 * scale), ink with { A = 0.6 });
    }
}
