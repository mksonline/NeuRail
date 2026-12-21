using SkiaSharp;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// The hand that draws in a final video (M13.2b; SkiaSharp since M13.4c): a marker pen held by a simple hand, drawn in
/// code (no image asset), with the pen's tip at the point being drawn. Drafts show a pen dot instead.
/// </summary>
public static class HandSprite
{
    private static readonly SKColor Skin = new(241, 201, 165);
    private static readonly SKColor SkinLine = new(150, 110, 85);
    private static readonly SKColor Pen = new(45, 51, 59);
    private static readonly SKColor PenCap = new(110, 118, 129);

    // In board pixels at 1080p, the tip at (0, 0), the pen leaning to the lower right.
    private static readonly SKPoint[] PenBody = [new(4, 6), new(26, -4), new(190, 150), new(168, 172)];
    private static readonly SKPoint[] PenTip = [new(0, 0), new(26, -4), new(4, 6)];
    private static readonly SKPoint[] Band = [new(120, 86), new(142, 76), new(160, 92), new(138, 104)];
    private static readonly SKPoint[] Hand =
    [
        new(96, 70), new(122, 52), new(150, 58), new(186, 82), new(232, 104), new(262, 140), new(268, 190), new(240, 236), new(186, 250), new(140, 232), new(112, 196), new(100, 150), new(86, 112),
    ];

    /// <summary>Draws the hand with its pen tip at a point.</summary>
    /// <param name="canvas">The frame.</param>
    /// <param name="x">The tip's x, in pixels.</param>
    /// <param name="y">The tip's y.</param>
    /// <param name="scale">Frame pixels per 1080p pixel.</param>
    /// <param name="ink">The pen's ink, for its tip.</param>
    public static void Draw(SKCanvas canvas, float x, float y, float scale, SKColor ink)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        using var paint = new SKPaint { IsAntialias = true };
        Fill(canvas, paint, PenBody, x, y, scale, Pen);
        Fill(canvas, paint, PenTip, x, y, scale, ink);
        Fill(canvas, paint, Band, x, y, scale, PenCap);
        using var hand = Shape(Hand, x, y, scale);
        paint.Color = Skin;
        canvas.DrawPath(hand, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = Math.Max(1, 3 * scale);
        paint.StrokeJoin = SKStrokeJoin.Round;
        paint.Color = SkinLine;
        canvas.DrawPath(hand, paint);
    }

    /// <summary>Draws the draft's pen dot at a point.</summary>
    /// <param name="canvas">The frame.</param>
    /// <param name="x">The x, in pixels.</param>
    /// <param name="y">The y.</param>
    /// <param name="scale">Frame pixels per 1080p pixel.</param>
    /// <param name="ink">The dot's colour.</param>
    public static void Dot(SKCanvas canvas, float x, float y, float scale, SKColor ink)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        using var paint = new SKPaint { IsAntialias = true, Color = ink.WithAlpha(153) };
        canvas.DrawCircle(x, y, Math.Max(4, 14 * scale) / 2, paint);
    }

    private static void Fill(SKCanvas canvas, SKPaint paint, SKPoint[] shape, float x, float y, float scale, SKColor color)
    {
        using var path = Shape(shape, x, y, scale);
        paint.Color = color;
        canvas.DrawPath(path, paint);
    }

    private static SKPath Shape(SKPoint[] shape, float x, float y, float scale)
    {
        using var builder = new SKPathBuilder();
        builder.AddPoly([.. shape.Select(point => new SKPoint(x + (point.X * scale), y + (point.Y * scale)))], close: true);
        return builder.Detach();
    }
}
