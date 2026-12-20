using System.Runtime.CompilerServices;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Infrastructure.Media;

/// <summary>
/// Draws a doodle scene into video frames (M13.2b, <see cref="IFrameRenderer"/>): each element's strokes, letters and
/// picture are revealed over its time window on a persistent canvas, so a frame only adds the piece being drawn and the
/// hand; frames nothing changes in are sent once with a repeat count. Text is lettered from an installed TrueType font
/// (<see cref="FontFinder"/>); pictures are decoded once by the video encoder (FFmpeg).
/// </summary>
/// <param name="fonts">Finds the font.</param>
/// <param name="encoder">Decodes pictures.</param>
public sealed class DoodleFrameRenderer(FontFinder fonts, IVideoEncoder encoder) : IFrameRenderer
{
    private static readonly RgbaColor InkColor = new(31, 35, 40);
    private static readonly RgbaColor SoftColor = new(140, 149, 159);
    private static readonly RgbaColor BadgeColor = new(207, 34, 46);

    /// <summary>How much longer a letter takes to draw than a stroke of its width.</summary>
    private const double LetterWeight = 1.5;

    /// <inheritdoc />
    public Task<string?> FontAsync(DoodleStyle style, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(style);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(fonts.Find(style.Font)?.Family);
    }

    /// <inheritdoc />
    /// <remarks>A frame's pixels are valid until the next one is asked for: the canvas is reused.</remarks>
    public async IAsyncEnumerable<VideoFrame> RenderAsync(DoodleScene scene, VideoFormat format, DoodleStyle style, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(style);
        var total = Math.Max(1, (int)Math.Round(scene.Duration.TotalSeconds * format.Fps));
        var scale = format.Width / DoodleScene.BoardWidth;
        var accent = RgbaColor.Parse(style.Accent, new RgbaColor(31, 111, 235));
        var font = fonts.Find(style.Font);
        var board = new DoodleRasterizer(format.Width, format.Height);
        var frame = new DoodleRasterizer(format.Width, format.Height);
        if (scene.Card is { } card)
        {
            Letter(board, font, card.Split('\n'), format, scale);
            Badge(board, font, style, scale);
            yield return new VideoFrame(board.Pixels, total);
            yield break;
        }

        Badge(board, font, style, scale);
        var elements = new List<Drawing>();
        foreach (var element in scene.Elements.Take(DoodleScene.MaxElements))
        {
            var reveal = scene.Reveals.FirstOrDefault(item => item.Element == element.Id);
            var picture = element.Image is { } image ? await DecodeAsync(image, element.Bounds, scale, cancellationToken).ConfigureAwait(false) : null;
            elements.Add(new Drawing(Pieces(element, picture, font, scale, accent), reveal?.From.TotalSeconds ?? 0, reveal?.To.TotalSeconds ?? 0));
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
                var share = drawing.Progress(seconds);
                var drawn = share * drawing.Length;
                var start = 0.0;
                foreach (var piece in drawing.Pieces)
                {
                    var end = start + piece.Length;
                    if (drawn >= end - 1e-9 && !piece.Done)
                    {
                        piece.Draw(board, 1);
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
                yield return new VideoFrame(frame.Pixels, pending);
            }

            frame.CopyFrom(board);
            (double X, double Y)? tip = null;
            foreach (var (piece, share) in live)
            {
                tip = piece.Draw(frame, share) ?? tip;
            }

            if (tip is { } pen)
            {
                if (style.Hand && !style.Simplified)
                {
                    HandSprite.Draw(frame, pen.X, pen.Y, scale, InkColor);
                }
                else
                {
                    HandSprite.Dot(frame, pen.X, pen.Y, scale, accent);
                }
            }

            pending = 1;
            pendingIsBoard = live.Count == 0;
        }

        if (pending > 0)
        {
            yield return new VideoFrame(frame.Pixels, pending);
        }
    }

    /// <summary>The pieces of an element in drawing order: strokes, labels, then lines of text, then the picture.</summary>
    internal static List<Piece> Pieces(DoodleElement element, DecodedPicture? picture, TrueTypeFont? font, double scale, RgbaColor accent)
    {
        RgbaColor Color(DoodleInk ink) => ink switch
        {
            DoodleInk.Accent => accent,
            DoodleInk.Soft => SoftColor,
            _ => InkColor,
        };

        var pieces = new List<Piece>();
        foreach (var stroke in element.Strokes)
        {
            var points = stroke.Points.Take(DoodleScene.MaxPoints).Select(point => (point.X * scale, point.Y * scale)).ToList();
            if (points.Count > 0)
            {
                pieces.Add(new StrokePiece(points, Math.Max(1, stroke.Width * scale), Color(stroke.Ink), stroke.Closed, stroke.Hatch));
            }
        }

        if (font is not null)
        {
            foreach (var label in element.Labels)
            {
                pieces.AddRange(Glyphs(font, label.Text, label.X * scale, label.Y * scale, label.Size * scale, label.Anchor, double.MaxValue, Color(label.Ink)));
            }

            for (var line = 0; line < element.Lines.Count; line++)
            {
                pieces.AddRange(Glyphs(font, element.Lines[line], element.Bounds.X * scale, element.Baseline(line) * scale, element.FontSize * scale, DoodleAnchor.Start, element.Bounds.W * scale, Color(element.TextInk)));
            }
        }

        if (picture is not null)
        {
            pieces.Add(new PicturePiece(picture, element.Bounds.X * scale, element.Bounds.Y * scale, element.Bounds.W * scale, element.Bounds.H * scale));
        }
        else if (element.Kind == DoodleElementKind.Image)
        {
            // A picture that couldn't be decoded: a crossed frame where it would be.
            var (x, y, w, h) = (element.Bounds.X * scale, element.Bounds.Y * scale, element.Bounds.W * scale, element.Bounds.H * scale);
            pieces.Add(new StrokePiece([(x, y), (x + w, y), (x + w, y + h), (x, y + h)], Math.Max(1, 3 * scale), SoftColor, true, false));
            pieces.Add(new StrokePiece([(x, y), (x + w, y + h)], Math.Max(1, 2 * scale), SoftColor, false, false));
        }

        return pieces;
    }

    /// <summary>A text's letters as filled pieces, laid on a baseline and squeezed to fit a width.</summary>
    internal static IEnumerable<Piece> Glyphs(TrueTypeFont font, string text, double x, double baseline, double size, DoodleAnchor anchor, double maxWidth, RgbaColor color)
    {
        var unit = size / font.UnitsPerEm;
        var width = font.Measure(text) * unit;
        var squeeze = width > maxWidth && width > 0 ? maxWidth / width : 1;
        var left = anchor switch
        {
            DoodleAnchor.Middle => x - (width * squeeze / 2),
            DoodleAnchor.End => x - (width * squeeze),
            _ => x,
        };
        var pen = left;
        foreach (var rune in text.EnumerateRunes())
        {
            var glyph = font.Glyph(rune.Value);
            var advance = font.Advance(glyph) * unit * squeeze;
            var outline = font.Outline(glyph);
            if (outline.Count > 0)
            {
                var origin = pen;
                var contours = outline.Select(contour => (IReadOnlyList<(double X, double Y)>)[.. contour.Select(point => (origin + (point.X * unit * squeeze), baseline - (point.Y * unit)))]).ToList();
                yield return new GlyphPiece(contours, color, Math.Max(1, advance * LetterWeight), (pen + advance, baseline));
            }

            pen += advance;
        }
    }

    private async Task<DecodedPicture?> DecodeAsync(DoodleImage image, DoodleBox box, double scale, CancellationToken cancellationToken)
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

    private static void Letter(DoodleRasterizer canvas, TrueTypeFont? font, IReadOnlyList<string> lines, VideoFormat format, double scale)
    {
        if (font is null)
        {
            return;
        }

        var size = 64 * scale;
        var top = (format.Height / 2.0) - ((lines.Count - 1) * size * 0.65);
        for (var line = 0; line < lines.Count; line++)
        {
            foreach (var glyph in Glyphs(font, lines[line], format.Width / 2.0, top + (line * size * 1.3), line == 0 ? size : size * 0.6, DoodleAnchor.Middle, format.Width * 0.9, line == 0 ? InkColor : SoftColor))
            {
                glyph.Draw(canvas, 1);
            }
        }
    }

    private static void Badge(DoodleRasterizer canvas, TrueTypeFont? font, DoodleStyle style, double scale)
    {
        if (style.Badge is not { Length: > 0 } badge)
        {
            return;
        }

        var right = canvas.Width - (40 * scale);
        var top = 30 * scale;
        var width = (40 + (badge.Length * 30)) * scale;
        var height = 64 * scale;
        canvas.Fill([[(right - width, top), (right, top), (right, top + height), (right - width, top + height)]], BadgeColor);
        if (font is not null)
        {
            foreach (var glyph in Glyphs(font, badge, right - (width / 2), top + (46 * scale), 40 * scale, DoodleAnchor.Middle, width, RgbaColor.White))
            {
                glyph.Draw(canvas, 1);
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
    internal abstract class Piece
    {
        public abstract double Length { get; }

        public bool Done { get; set; }

        /// <summary>Draws the share of the piece revealed so far, and gives where the pen is.</summary>
        public abstract (double X, double Y)? Draw(DoodleRasterizer canvas, double share);
    }

    private sealed class StrokePiece(List<(double X, double Y)> points, double width, RgbaColor color, bool closed, bool hatch) : Piece
    {
        private readonly List<(double X, double Y)> _path = closed && points.Count > 2 ? [.. points, points[0]] : points;

        public override double Length { get; } = Math.Max(1, PathLength(closed && points.Count > 2 ? [.. points, points[0]] : points));

        public override (double X, double Y)? Draw(DoodleRasterizer canvas, double share)
        {
            if (share >= 1)
            {
                if (hatch && points.Count > 2)
                {
                    canvas.Fill([points], color with { A = 0.55 }, hatch: true);
                }

                canvas.Stroke(points, width, color, closed);
                return null;
            }

            var prefix = Prefix(_path, share * Length);
            canvas.Stroke(prefix, width, color);
            return prefix[^1];
        }

        private static double PathLength(List<(double X, double Y)> path)
        {
            double length = 0;
            for (var index = 1; index < path.Count; index++)
            {
                length += Distance(path[index - 1], path[index]);
            }

            return length;
        }

        private static List<(double X, double Y)> Prefix(List<(double X, double Y)> path, double length)
        {
            var prefix = new List<(double X, double Y)> { path[0] };
            for (var index = 1; index < path.Count; index++)
            {
                var segment = Distance(path[index - 1], path[index]);
                if (segment >= length)
                {
                    var t = segment > 0 ? length / segment : 0;
                    prefix.Add((path[index - 1].X + ((path[index].X - path[index - 1].X) * t), path[index - 1].Y + ((path[index].Y - path[index - 1].Y) * t)));
                    return prefix;
                }

                length -= segment;
                prefix.Add(path[index]);
            }

            return prefix;
        }

        private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
    }

    private sealed class GlyphPiece(List<IReadOnlyList<(double X, double Y)>> contours, RgbaColor color, double length, (double X, double Y) end) : Piece
    {
        public override double Length => length;

        public override (double X, double Y)? Draw(DoodleRasterizer canvas, double share)
        {
            // A letter appears whole once its turn has passed; while it is being drawn, it fades in under the pen.
            canvas.Fill(contours, share >= 1 ? color : color with { A = color.A * share });
            return share >= 1 ? null : end;
        }
    }

    private sealed class PicturePiece(DecodedPicture picture, double x, double y, double width, double height) : Piece
    {
        public override double Length => Math.Max(200, width);

        public override (double X, double Y)? Draw(DoodleRasterizer canvas, double share)
        {
            canvas.DrawPicture(picture.Rgba.Span, picture.Width, picture.Height, x, y, width, height, Math.Clamp(share, 0, 1));
            return null;
        }
    }
}
