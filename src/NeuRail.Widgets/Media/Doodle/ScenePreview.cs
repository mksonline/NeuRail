using System.Globalization;
using System.Security;
using System.Text;
using NeuRail.Core.Rendering.Doodle;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>
/// What *Preview plan* shows for Doodle Video (M13.2 plan §4 "Stages", §12a): a scene strip, one small board per scene
/// with its strokes and lettering as vectors, and the script with each beat's time, what it draws and what it says.
/// </summary>
internal static class ScenePreview
{
    /// <summary>A thumbnail's width in the strip.</summary>
    public const double ThumbWidth = 320;

    /// <summary>Thumbnails per row.</summary>
    public const int PerRow = 4;

    private const double Scale = ThumbWidth / DoodleScene.BoardWidth;
    private const double ThumbHeight = DoodleScene.BoardHeight * Scale;
    private const double Caption = 34;
    private const double Gap = 16;

    /// <summary>The scene strip as SVG.</summary>
    /// <param name="scenes">The timed scenes.</param>
    /// <param name="accent">The accent colour (`#RRGGBB`).</param>
    /// <returns>The SVG text.</returns>
    public static string Svg(IReadOnlyList<TimedScene> scenes, string accent)
    {
        var rows = Math.Max(1, (scenes.Count + PerRow - 1) / PerRow);
        var width = (PerRow * (ThumbWidth + Gap)) + Gap;
        var height = (rows * (ThumbHeight + Caption + Gap)) + Gap;
        var svg = new StringBuilder();
        svg.Append(Invariant($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width:0}\" height=\"{height:0}\" viewBox=\"0 0 {width:0} {height:0}\" font-family=\"sans-serif\">"));
        svg.Append(Invariant($"<rect width=\"{width:0}\" height=\"{height:0}\" fill=\"#F4F4F4\"/>"));
        for (var index = 0; index < scenes.Count; index++)
        {
            var (column, row) = (index % PerRow, index / PerRow);
            var (x, y) = (Gap + (column * (ThumbWidth + Gap)), Gap + (row * (ThumbHeight + Caption + Gap)));
            svg.Append(Invariant($"<g transform=\"translate({x:0.#},{y:0.#})\">"));
            svg.Append(Invariant($"<rect width=\"{ThumbWidth:0}\" height=\"{ThumbHeight:0}\" fill=\"#FFFFFF\" stroke=\"#CCCCCC\"/>"));
            svg.Append(Invariant($"<g transform=\"scale({Scale:0.#####})\">"));
            foreach (var element in scenes[index].Draft.Elements)
            {
                Element(svg, element, accent);
            }

            svg.Append("</g>");
            var scene = scenes[index];
            svg.Append(Invariant($"<text x=\"0\" y=\"{ThumbHeight + 22:0}\" font-size=\"14\" fill=\"#222222\">{index + 1}. {Escape(Cut(scene.Draft.Scene.Title, 30))} · {Clock(scene.DurationSec)}</text>"));
            svg.Append("</g>");
        }

        return svg.Append("</svg>").ToString();
    }

    /// <summary>The script: each scene with its times, and each beat with what it draws and says.</summary>
    /// <param name="scenes">The timed scenes.</param>
    /// <param name="estimated">Whether the timings are estimated (no voice yet).</param>
    /// <returns>The script as Markdown.</returns>
    public static string Script(IReadOnlyList<TimedScene> scenes, bool estimated)
    {
        var length = TimingPlanner.Length(scenes);
        var script = new StringBuilder();
        script.Append(Invariant($"# Doodle video plan: {scenes.Count} scene{(scenes.Count == 1 ? string.Empty : "s")}, {Clock(length)}"));
        script.Append(estimated ? " (estimated at 150 words a minute)\n\n" : "\n\n");
        for (var index = 0; index < scenes.Count; index++)
        {
            var scene = scenes[index];
            script.Append(Invariant($"## {index + 1}. {scene.Draft.Scene.Title} ({Clock(scene.StartSec)}–{Clock(scene.StartSec + scene.DurationSec)})\n\n"));
            foreach (var beat in scene.Beats)
            {
                var draws = beat.Plan.Draw.Count == 0 ? "holds" : "draws " + string.Join(", ", beat.Plan.Draw);
                script.Append(Invariant($"- {Clock(scene.StartSec + beat.StartSec)} {draws}"));
                script.Append(beat.Plan.Beat.Spoken.Length > 0 ? $": “{beat.Plan.Beat.Spoken}”\n" : "\n");
            }

            script.Append('\n');
        }

        return script.ToString();
    }

    /// <summary>A length as `m:ss`.</summary>
    /// <param name="seconds">Seconds.</param>
    /// <returns>The clock text.</returns>
    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Round(Math.Max(0, seconds)));
        return Invariant($"{(int)time.TotalMinutes}:{time.Seconds:00}");
    }

    private static void Element(StringBuilder svg, DoodleElement element, string accent)
    {
        foreach (var stroke in element.Strokes)
        {
            var points = string.Join(' ', stroke.Points.Select(point => Invariant($"{point.X:0.#},{point.Y:0.#}")));
            svg.Append(Invariant($"<{(stroke.Closed ? "polygon" : "polyline")} points=\"{points}\" fill=\"none\" stroke=\"{Ink(stroke.Ink, accent)}\" stroke-width=\"{stroke.Width:0.#}\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>"));
        }

        if (element.Kind == DoodleElementKind.Image)
        {
            var box = element.Bounds;
            svg.Append(Invariant($"<rect x=\"{box.X:0.#}\" y=\"{box.Y:0.#}\" width=\"{box.W:0.#}\" height=\"{box.H:0.#}\" fill=\"#E8E8E8\" stroke=\"#999999\" stroke-width=\"4\"/>"));
        }

        for (var line = 0; line < element.Lines.Count; line++)
        {
            svg.Append(Invariant($"<text x=\"{element.Bounds.X:0.#}\" y=\"{element.Baseline(line):0.#}\" font-size=\"{element.FontSize:0.#}\" fill=\"{Ink(element.TextInk, accent)}\">{Escape(element.Lines[line])}</text>"));
        }

        foreach (var label in element.Labels)
        {
            var anchor = label.Anchor switch { DoodleAnchor.Middle => "middle", DoodleAnchor.End => "end", _ => "start" };
            svg.Append(Invariant($"<text x=\"{label.X:0.#}\" y=\"{label.Y:0.#}\" font-size=\"{label.Size:0.#}\" text-anchor=\"{anchor}\" fill=\"{Ink(label.Ink, accent)}\">{Escape(label.Text)}</text>"));
        }
    }

    private static string Ink(DoodleInk ink, string accent) => ink switch
    {
        DoodleInk.Accent => accent,
        DoodleInk.Soft => "#8A8A8A",
        _ => "#222222",
    };

    private static string Escape(string text) => SecurityElement.Escape(text) ?? string.Empty;

    private static string Cut(string text, int length) => text.Length > length ? text[..(length - 1)] + "…" : text;

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
