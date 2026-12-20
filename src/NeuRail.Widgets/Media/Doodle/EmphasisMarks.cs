using System.Globalization;
using NeuRail.Core.Rendering.Doodle;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>
/// HIGHLIGHT marks (M13.2 plan §5 "HIGHLIGHT"): each named word is underlined in accent, or circled when it is a single
/// number, at the moment the voice says it (from the word timings), under the line or label of the scene that shows it.
/// A word no element shows gets no mark.
/// </summary>
internal static class EmphasisMarks
{
    /// <summary>How long a mark takes to draw, in seconds.</summary>
    public const double DrawSec = 0.4;

    /// <summary>The marks' pen width.</summary>
    public const double PenWidth = 6;

    private const int CirclePoints = 32;

    /// <summary>The marks of a scene, as extra elements and their reveals.</summary>
    /// <param name="scene">The timed scene.</param>
    /// <param name="room">How many elements the scene may still add.</param>
    /// <returns>The marks.</returns>
    public static List<(DoodleElement Element, DoodleReveal Reveal)> For(TimedScene scene, int room)
    {
        var marks = new List<(DoodleElement, DoodleReveal)>();
        foreach (var emphasis in scene.Beats.SelectMany(beat => beat.Emphasis))
        {
            if (marks.Count >= room)
            {
                break;
            }

            if (Find(scene.Draft.Elements, emphasis.Text) is not { } box)
            {
                continue;
            }

            var id = $"emphasis-{marks.Count + 1}";
            var stroke = IsNumber(emphasis.Text) ? Circle(box) : Underline(box);
            var element = new DoodleElement(id, DoodleElementKind.Path, Bounds(stroke)) { Strokes = [stroke] };
            var duration = Math.Max(0.05, Math.Min(DrawSec, scene.DurationSec - emphasis.AtSec));
            var from = Math.Clamp(emphasis.AtSec, 0, Math.Max(0, scene.DurationSec - duration));
            marks.Add((element, new DoodleReveal(id, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(from + duration))));
        }

        return marks;
    }

    /// <summary>Where a phrase is written in the scene: the box around it on the first line or label that shows it.</summary>
    /// <param name="elements">The scene's elements.</param>
    /// <param name="phrase">The phrase.</param>
    /// <returns>The box, or null when nothing shows it.</returns>
    internal static DoodleBox? Find(IReadOnlyList<DoodleElement> elements, string phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase))
        {
            return null;
        }

        foreach (var element in elements)
        {
            for (var line = 0; line < element.Lines.Count; line++)
            {
                var at = element.Lines[line].IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
                if (at >= 0)
                {
                    var letter = element.FontSize * DoodleShapes.LetterWidth;
                    return new DoodleBox(element.Bounds.X + (at * letter), element.Baseline(line) - element.FontSize, phrase.Length * letter, element.FontSize);
                }
            }

            foreach (var label in element.Labels)
            {
                var at = label.Text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
                if (at >= 0)
                {
                    var letter = label.Size * DoodleShapes.LetterWidth;
                    var width = label.Text.Length * letter;
                    var left = label.Anchor switch
                    {
                        DoodleAnchor.Middle => label.X - (width / 2),
                        DoodleAnchor.End => label.X - width,
                        _ => label.X,
                    };
                    return new DoodleBox(left + (at * letter), label.Y - label.Size, phrase.Length * letter, label.Size);
                }
            }
        }

        return null;
    }

    /// <summary>Whether a phrase is a single number, such as <c>12%</c>, <c>$1.2M</c> or <c>4,100</c>.</summary>
    /// <param name="phrase">The phrase.</param>
    /// <returns>Whether it is circled rather than underlined.</returns>
    internal static bool IsNumber(string phrase)
    {
        var core = phrase.Trim().TrimStart('$', '€', '£', '+', '-', '−').TrimEnd('%', 'k', 'K', 'm', 'M', 'b', 'B', '×', 'x');
        return core.Length > 0 && decimal.TryParse(core, NumberStyles.Number, CultureInfo.InvariantCulture, out _);
    }

    private static DoodleStroke Underline(DoodleBox box)
    {
        var y = box.Y + box.H + (box.H * 0.18);
        return new DoodleStroke([new DoodlePoint(box.X, y), new DoodlePoint(box.X + (box.W / 2), y + 3), new DoodlePoint(box.X + box.W, y)], PenWidth, DoodleInk.Accent);
    }

    private static DoodleStroke Circle(DoodleBox box)
    {
        var (cx, cy) = (box.X + (box.W / 2), box.Y + (box.H * 0.55));
        var (rx, ry) = ((box.W / 2) + (box.H * 0.45), box.H * 0.85);
        var points = Enumerable.Range(0, CirclePoints + 1)
            .Select(index => (Math.PI * 2 * index / CirclePoints) - (Math.PI / 2))
            .Select(angle => new DoodlePoint(cx + (rx * Math.Cos(angle)), cy + (ry * Math.Sin(angle))))
            .ToList();
        return new DoodleStroke(points, PenWidth, DoodleInk.Accent);
    }

    private static DoodleBox Bounds(DoodleStroke stroke)
    {
        var (left, top) = (stroke.Points.Min(point => point.X), stroke.Points.Min(point => point.Y));
        return new DoodleBox(left, top, Math.Max(1, stroke.Points.Max(point => point.X) - left), Math.Max(1, stroke.Points.Max(point => point.Y) - top));
    }
}
