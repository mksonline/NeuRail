using System.Runtime.CompilerServices;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using SkiaSharp;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// Draws a doodle scene into video frames with SkiaSharp (M13.4c, DEC-099; <see cref="IFrameRenderer"/>): each element's
/// strokes, letters and picture are revealed over its time window on a persistent board, so a frame only adds the piece
/// being drawn and the hand; frames nothing changes in are sent once with a repeat count. Letters come from an installed
/// font (<see cref="FontFinder"/>) and are traced contour by contour, then filled; pictures are decoded once by the video
/// encoder (FFmpeg), which already checks them.
/// </summary>
/// <param name="fonts">Finds the font.</param>
/// <param name="encoder">Decodes pictures.</param>
public sealed class SkiaFrameRenderer(FontFinder fonts, IVideoEncoder encoder) : IFrameRenderer
{
    private static readonly SKColor InkColor = new(31, 35, 40);
    private static readonly SKColor SoftColor = new(140, 149, 159);
    private static readonly SKColor BadgeColor = new(207, 34, 46);
    private static readonly SKColor DefaultAccent = new(31, 111, 235);

    /// <summary>How much longer a letter takes to draw than a stroke of its width.</summary>
    private const double LetterWeight = 1.5;

    /// <inheritdoc />
    public Task<string?> FontAsync(DoodleStyle style, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(style);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(fonts.Find(style.Font)?.FamilyName);
    }

    /// <inheritdoc />
    /// <remarks>A frame's pixels are valid until the next one is asked for: the buffer is reused.</remarks>
    public async IAsyncEnumerable<VideoFrame> RenderAsync(DoodleScene scene, VideoFormat format, DoodleStyle style, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(style);
        var total = Math.Max(1, (int)Math.Round(scene.Duration.TotalSeconds * format.Fps));
        var scale = (float)(format.Width / DoodleScene.BoardWidth);
        var accent = Parse(style.Accent);
        var typeface = fonts.Find(style.Font);
        var info = new SKImageInfo(format.Width, format.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var board = new SKBitmap(info);
        using var frame = new SKBitmap(info);
        using var boardCanvas = new SKCanvas(board);
        using var frameCanvas = new SKCanvas(frame);
        var pixels = new byte[info.BytesSize];
        boardCanvas.Clear(SKColors.White);
        if (scene.Card is { } card)
        {
            Letter(boardCanvas, typeface, card.Split('\n'), format, scale);
            Badge(boardCanvas, typeface, style, format.Width, scale);
            yield return new VideoFrame(Copy(board, pixels), total);
            yield break;
        }

        Badge(boardCanvas, typeface, style, format.Width, scale);
        var elements = new List<Drawing>();
        try
        {
            foreach (var element in scene.Elements.Take(DoodleScene.MaxElements))
            {
                var reveal = scene.Reveals.FirstOrDefault(item => item.Element == element.Id);
                var picture = element.Image is { } image ? await DecodeAsync(image, element.Bounds, scale, cancellationToken).ConfigureAwait(false) : null;
                elements.Add(new Drawing(Pieces(element, picture, typeface, scale, accent), reveal?.From.TotalSeconds ?? 0, reveal?.To.TotalSeconds ?? 0));
            }

            var pending = 0;
            var pendingIsBoard = false;
            for (var index = 0; index < total; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var seconds = index / (double)format.Fps;
                var committed = false;
                var live = new List<(Piece Piece, double Share)>();
                foreach (var drawing in elements)
                {
                    var drawn = drawing.Progress(seconds) * drawing.Length;
                    var start = 0.0;
                    foreach (var piece in drawing.Pieces)
                    {
                        var end = start + piece.Length;
                        if (drawn >= end - 1e-9 && !piece.Done)
                        {
                            piece.Draw(boardCanvas, 1);
                            piece.Done = true;
                            committed = true;
                        }
                        else if (drawn > start && drawn < end && !piece.Done)
                        {
                            live.Add((piece, (drawn - start) / piece.Length));
                        }

                        start = end;
                    }
                }

                if (live.Count == 0 && !committed && pendingIsBoard)
                {
                    pending++;
                    continue;
                }

                if (pending > 0)
                {
                    yield return new VideoFrame(pixels, pending);
                }

                board.GetPixelSpan().CopyTo(frame.GetPixelSpan());
                SKPoint? tip = null;
                foreach (var (piece, share) in live)
                {
                    tip = piece.Draw(frameCanvas, share) ?? tip;
                }

                if (tip is { } pen)
                {
                    if (style.Hand && !style.Simplified)
                    {
                        HandSprite.Draw(frameCanvas, pen.X, pen.Y, scale, InkColor);
                    }
                    else
                    {
                        HandSprite.Dot(frameCanvas, pen.X, pen.Y, scale, accent);
                    }
                }

                frameCanvas.Flush();
                Copy(frame, pixels);
                pending = 1;
                pendingIsBoard = live.Count == 0;
            }

            if (pending > 0)
            {
                yield return new VideoFrame(pixels, pending);
            }
        }
        finally
        {
            foreach (var piece in elements.SelectMany(drawing => drawing.Pieces))
            {
                piece.Dispose();
            }
        }
    }

    /// <summary>The pieces of an element in drawing order: strokes, labels, then lines of text, then the picture.</summary>
    internal static List<Piece> Pieces(DoodleElement element, DecodedPicture? picture, SKTypeface? typeface, float scale, SKColor accent)
    {
        SKColor Color(DoodleInk ink) => ink switch
        {
            DoodleInk.Accent => accent,
            DoodleInk.Soft => SoftColor,
            _ => InkColor,
        };

        var pieces = new List<Piece>();
        foreach (var stroke in element.Strokes)
        {
            var points = stroke.Points.Take(DoodleScene.MaxPoints).Select(point => new SKPoint((float)point.X * scale, (float)point.Y * scale)).ToList();
            if (points.Count > 0)
            {
                pieces.Add(new StrokePiece(points, Math.Max(1, (float)stroke.Width * scale), Color(stroke.Ink), stroke.Closed, stroke.Hatch, scale));
            }
        }

        if (typeface is not null)
        {
            foreach (var label in element.Labels)
            {
                pieces.AddRange(Glyphs(typeface, label.Text, (float)label.X * scale, (float)label.Y * scale, (float)label.Size * scale, label.Anchor, float.MaxValue, Color(label.Ink)));
            }

            for (var line = 0; line < element.Lines.Count; line++)
            {
                pieces.AddRange(Glyphs(typeface, element.Lines[line], (float)element.Bounds.X * scale, (float)element.Baseline(line) * scale, (float)element.FontSize * scale, DoodleAnchor.Start, (float)element.Bounds.W * scale, Color(element.TextInk)));
            }
        }

        var (x, y, w, h) = ((float)element.Bounds.X * scale, (float)element.Bounds.Y * scale, (float)element.Bounds.W * scale, (float)element.Bounds.H * scale);
        if (picture is not null)
        {
            pieces.Add(new PicturePiece(picture, SKRect.Create(x, y, w, h)));
        }
        else if (element.Kind == DoodleElementKind.Image)
        {
            // A picture that couldn't be decoded: a crossed frame where it would be.
            pieces.Add(new StrokePiece([new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)], Math.Max(1, 3 * scale), SoftColor, true, false, scale));
            pieces.Add(new StrokePiece([new(x, y), new(x + w, y + h)], Math.Max(1, 2 * scale), SoftColor, false, false, scale));
        }

        return pieces;
    }

    /// <summary>A text's letters as pieces traced then filled, laid on a baseline and squeezed to fit a width.</summary>
    internal static IEnumerable<Piece> Glyphs(SKTypeface typeface, string text, float x, float baseline, float size, DoodleAnchor anchor, float maxWidth, SKColor color)
    {
        using var font = new SKFont(typeface, size) { Subpixel = true };
        var glyphs = font.GetGlyphs(text);
        var advances = font.GetGlyphWidths(glyphs);
        var width = advances.Sum();
        var squeeze = width > maxWidth && width > 0 ? maxWidth / width : 1;
        var left = anchor switch
        {
            DoodleAnchor.Middle => x - (width * squeeze / 2),
            DoodleAnchor.End => x - (width * squeeze),
            _ => x,
        };
        var pen = left;
        var pieces = new List<Piece>();
        for (var index = 0; index < glyphs.Length; index++)
        {
            var advance = advances[index] * squeeze;
            if (glyphs[index] != 0 && font.GetGlyphPath(glyphs[index]) is { } outline)
            {
                if (outline.IsEmpty)
                {
                    outline.Dispose();
                }
                else
                {
                    var place = SKMatrix.CreateScaleTranslation(squeeze, 1, pen, baseline);
                    outline.Transform(in place);
                    pieces.Add(new GlyphPiece(outline, color, Math.Max(1, advance * LetterWeight), new SKPoint(pen + advance, baseline), Math.Max(1, size / 24)));
                }
            }

            pen += advance;
        }

        return pieces;
    }

    private static SKColor Parse(string? hex) => SKColor.TryParse(hex, out var color) ? color.WithAlpha(255) : DefaultAccent;

    private static byte[] Copy(SKBitmap bitmap, byte[] pixels)
    {
        bitmap.GetPixelSpan().CopyTo(pixels);
        return pixels;
    }

    private async Task<DecodedPicture?> DecodeAsync(DoodleImage image, DoodleBox box, float scale, CancellationToken cancellationToken)
    {
        try
        {
            return await encoder.DecodePictureAsync(image.Content, Math.Max(1, (int)Math.Round(box.W * scale)), Math.Max(1, (int)Math.Round(box.H * scale)), cancellationToken).ConfigureAwait(false);
        }
        catch (WidgetException)
        {
            return null;
        }
    }

    private static void Letter(SKCanvas canvas, SKTypeface? typeface, IReadOnlyList<string> lines, VideoFormat format, float scale)
    {
        if (typeface is null)
        {
            return;
        }

        var size = 64 * scale;
        var top = (format.Height / 2f) - ((lines.Count - 1) * size * 0.65f);
        for (var line = 0; line < lines.Count; line++)
        {
            foreach (var glyph in Glyphs(typeface, lines[line], format.Width / 2f, top + (line * size * 1.3f), line == 0 ? size : size * 0.6f, DoodleAnchor.Middle, format.Width * 0.9f, line == 0 ? InkColor : SoftColor))
            {
                glyph.Draw(canvas, 1);
                glyph.Dispose();
            }
        }
    }

    private static void Badge(SKCanvas canvas, SKTypeface? typeface, DoodleStyle style, int width, float scale)
    {
        if (style.Badge is not { Length: > 0 } badge)
        {
            return;
        }

        var right = width - (40 * scale);
        var top = 30 * scale;
        var boxWidth = (40f + (badge.Length * 30f)) * scale;
        using var paint = new SKPaint { IsAntialias = true, Color = BadgeColor };
        canvas.DrawRect(SKRect.Create(right - boxWidth, top, boxWidth, 64 * scale), paint);
        if (typeface is not null)
        {
            foreach (var glyph in Glyphs(typeface, badge, right - (boxWidth / 2), top + (46 * scale), 40 * scale, DoodleAnchor.Middle, boxWidth, SKColors.White))
            {
                glyph.Draw(canvas, 1);
                glyph.Dispose();
            }
        }
    }

    private sealed record Drawing(List<Piece> Pieces, double From, double To)
    {
        public double Length { get; } = Pieces.Sum(piece => piece.Length);

        // Eased progress in the reveal window; an element without a window is drawn from the start.
        public double Progress(double seconds)
        {
            if (To <= From)
            {
                return 1;
            }

            var t = Math.Clamp((seconds - From) / (To - From), 0, 1);
            return t < 0.5 ? 2 * t * t : 1 - (2 * (1 - t) * (1 - t));
        }
    }

    /// <summary>A piece of drawing revealed in turn.</summary>
    internal abstract class Piece : IDisposable
    {
        public abstract double Length { get; }

        public bool Done { get; set; }

        /// <summary>Draws the share of the piece revealed so far, and gives where the pen is.</summary>
        public abstract SKPoint? Draw(SKCanvas canvas, double share);

        /// <inheritdoc />
        public virtual void Dispose()
        {
        }
    }

    private sealed class StrokePiece : Piece
    {
        private readonly SKPath _path;
        private readonly SKPathMeasure _measure;
        private readonly SKPaint _ink;
        private readonly SKPaint? _hatch;
        private readonly float _gap;

        public StrokePiece(List<SKPoint> points, float width, SKColor color, bool closed, bool hatch, float scale)
        {
            using (var builder = new SKPathBuilder())
            {
                builder.MoveTo(points[0]);
                for (var index = 1; index < points.Count; index++)
                {
                    builder.LineTo(points[index]);
                }

                if (closed && points.Count > 2)
                {
                    builder.Close();
                }

                _path = builder.Detach();
            }

            _measure = new SKPathMeasure(_path, closed && points.Count > 2);
            Length = Math.Max(1, _measure.Length);
            _ink = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = color };
            if (hatch && points.Count > 2)
            {
                _hatch = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, 3 * scale), Color = color.WithAlpha(140) };
                _gap = Math.Max(3, 14 * scale);
            }
        }

        public override double Length { get; }

        public override SKPoint? Draw(SKCanvas canvas, double share)
        {
            if (share >= 1)
            {
                if (_hatch is not null)
                {
                    Hatch(canvas);
                }

                canvas.DrawPath(_path, _ink);
                return null;
            }

            var distance = (float)(share * Length);
            using var segment = _measure.GetSegment(0, distance, true);
            if (segment is null || segment.PointCount < 2)
            {
                // A dot: the pen has only touched the board.
                _measure.GetPosition(0, out var start);
                canvas.DrawPoint(start, _ink);
                return start;
            }

            canvas.DrawPath(segment, _ink);
            return _measure.GetPosition(distance, out var tip) ? tip : null;
        }

        public override void Dispose()
        {
            _path.Dispose();
            _measure.Dispose();
            _ink.Dispose();
            _hatch?.Dispose();
        }

        // Diagonal lines inside the shape.
        private void Hatch(SKCanvas canvas)
        {
            var bounds = _path.Bounds;
            canvas.Save();
            canvas.ClipPath(_path, antialias: true);
            for (var offset = -bounds.Height; offset < bounds.Width; offset += _gap)
            {
                canvas.DrawLine(bounds.Left + offset, bounds.Bottom, bounds.Left + offset + bounds.Height, bounds.Top, _hatch);
            }

            canvas.Restore();
        }
    }

    private sealed class GlyphPiece : Piece
    {
        private readonly SKPath _outline;
        private readonly SKPaint _fill;
        private readonly SKPaint _trace;
        private readonly List<(SKPathMeasure Measure, float Start)> _contours = [];
        private readonly float _perimeter;
        private readonly SKPoint _end;

        public GlyphPiece(SKPath outline, SKColor color, double length, SKPoint end, float traceWidth)
        {
            _outline = outline;
            _end = end;
            Length = length;
            _fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = color };
            _trace = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = traceWidth, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = color };

            // Each contour in the order the font draws it, as one run of the pen.
            using var all = new SKPathMeasure(outline, forceClosed: true);
            do
            {
                if (all.Length > 0)
                {
                    using var contour = all.GetSegment(0, all.Length, true);
                    _contours.Add((new SKPathMeasure(contour, forceClosed: true), _perimeter));
                    _perimeter += all.Length;
                }
            }
            while (all.NextContour());
        }

        public override double Length { get; }

        public override SKPoint? Draw(SKCanvas canvas, double share)
        {
            // A letter is traced contour by contour under the pen, then filled once its turn has passed.
            if (share >= 1 || _perimeter <= 0)
            {
                canvas.DrawPath(_outline, _fill);
                return share >= 1 ? null : _end;
            }

            var drawn = (float)(share * _perimeter);
            SKPoint? tip = null;
            foreach (var (measure, start) in _contours)
            {
                if (drawn <= start)
                {
                    break;
                }

                var length = Math.Min(drawn - start, measure.Length);
                using var segment = measure.GetSegment(0, length, true);
                if (segment is not null)
                {
                    canvas.DrawPath(segment, _trace);
                }

                tip = measure.GetPosition(length, out var position) ? position : tip;
            }

            return tip ?? _end;
        }

        public override void Dispose()
        {
            _outline.Dispose();
            _fill.Dispose();
            _trace.Dispose();
            foreach (var (measure, _) in _contours)
            {
                measure.Dispose();
            }
        }
    }

    private sealed class PicturePiece : Piece
    {
        private readonly SKBitmap _bitmap;
        private readonly SKRect _target;
        private readonly SKPaint _paint = new();

        public PicturePiece(DecodedPicture picture, SKRect target)
        {
            _target = target;
            _bitmap = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            picture.Rgba.Span[..Math.Min(picture.Rgba.Length, _bitmap.ByteCount)].CopyTo(_bitmap.GetPixelSpan());
            _bitmap.NotifyPixelsChanged();
        }

        public override double Length => Math.Max(200, _target.Width);

        public override SKPoint? Draw(SKCanvas canvas, double share)
        {
            _paint.Color = SKColors.Black.WithAlpha((byte)Math.Round(Math.Clamp(share, 0, 1) * 255));
            using var image = SKImage.FromBitmap(_bitmap);
            canvas.DrawImage(image, _target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), _paint);
            return null;
        }

        public override void Dispose()
        {
            _bitmap.Dispose();
            _paint.Dispose();
        }
    }
}
