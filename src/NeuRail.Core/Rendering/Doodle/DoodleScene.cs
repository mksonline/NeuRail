namespace NeuRail.Core.Rendering.Doodle;

/// <summary>A point on the doodle board, in board units (the board is <see cref="DoodleScene.BoardWidth"/> × <see cref="DoodleScene.BoardHeight"/>).</summary>
/// <param name="X">From the left.</param>
/// <param name="Y">From the top.</param>
public readonly record struct DoodlePoint(double X, double Y);

/// <summary>A rectangle on the board.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="W">Width.</param>
/// <param name="H">Height.</param>
public sealed record DoodleBox(double X, double Y, double W, double H);

/// <summary>Which ink a stroke uses: dark line, the deck's accent, or a light grey for guides.</summary>
public enum DoodleInk
{
    /// <summary>Dark line on the white board.</summary>
    Ink,

    /// <summary>The deck theme's accent, for what the key message or HIGHLIGHT names.</summary>
    Accent,

    /// <summary>Light grey, for axes and guides.</summary>
    Soft,
}

/// <summary>
/// One pen stroke: a polyline drawn from its first point to its last (curves are flattened by the planner), optionally
/// closed and filled with hatching once drawn.
/// </summary>
/// <param name="Points">The points, at least two.</param>
/// <param name="Width">The pen's width in board units.</param>
/// <param name="Ink">The ink.</param>
public sealed record DoodleStroke(IReadOnlyList<DoodlePoint> Points, double Width, DoodleInk Ink)
{
    /// <summary>Whether the last point joins the first.</summary>
    public bool Closed { get; init; }

    /// <summary>Whether the closed shape is hatched once its outline is drawn.</summary>
    public bool Hatch { get; init; }

    /// <summary>The stroke's length along its points.</summary>
    public double Length
    {
        get
        {
            double length = 0;
            for (var index = 1; index < Points.Count; index++)
            {
                length += Distance(Points[index - 1], Points[index]);
            }

            return Closed && Points.Count > 2 ? length + Distance(Points[^1], Points[0]) : length;
        }
    }

    private static double Distance(DoodlePoint a, DoodlePoint b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}

/// <summary>What a doodle element is.</summary>
public enum DoodleElementKind
{
    /// <summary>Hand-lettered text: lines of text the renderer traces from a font's glyph outlines.</summary>
    Text,

    /// <summary>Strokes the planner drew: shapes, charts, doodles, underlines.</summary>
    Path,

    /// <summary>A picture that fades in.</summary>
    Image,
}

/// <summary>Where a label's anchor point sits relative to its text.</summary>
public enum DoodleAnchor
{
    /// <summary>The text starts at the point.</summary>
    Start,

    /// <summary>The text is centred on the point.</summary>
    Middle,

    /// <summary>The text ends at the point.</summary>
    End,
}

/// <summary>A short text inside a drawn element, such as a chart's category or value, lettered once the strokes are drawn.</summary>
/// <param name="Text">The text.</param>
/// <param name="X">The anchor's x.</param>
/// <param name="Y">The baseline's y.</param>
/// <param name="Size">The letters' height in board units.</param>
public sealed record DoodleLabel(string Text, double X, double Y, double Size)
{
    /// <summary>How the text sits on the anchor.</summary>
    public DoodleAnchor Anchor { get; init; }

    /// <summary>The label's ink.</summary>
    public DoodleInk Ink { get; init; } = DoodleInk.Ink;
}

/// <summary>A picture placed on the board.</summary>
/// <param name="MediaType"><c>image/png</c> or <c>image/jpeg</c>.</param>
/// <param name="Content">Its bytes.</param>
public sealed record DoodleImage(string MediaType, ReadOnlyMemory<byte> Content);

/// <summary>One thing drawn on the board.</summary>
/// <param name="Id">Its id, such as <c>title</c>, <c>chart1</c> or <c>point2</c>.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Bounds">Where it sits.</param>
public sealed record DoodleElement(string Id, DoodleElementKind Kind, DoodleBox Bounds)
{
    /// <summary>The strokes of a <see cref="DoodleElementKind.Path"/>, in drawing order.</summary>
    public IReadOnlyList<DoodleStroke> Strokes { get; init; } = [];

    /// <summary>Labels of a <see cref="DoodleElementKind.Path"/>, lettered in the last part of its reveal.</summary>
    public IReadOnlyList<DoodleLabel> Labels { get; init; } = [];

    /// <summary>The text lines of a <see cref="DoodleElementKind.Text"/>, already wrapped to the bounds.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>The letters' height (the font's em size) in board units.</summary>
    public double FontSize { get; init; } = 48;

    /// <summary>The text's ink.</summary>
    public DoodleInk TextInk { get; init; } = DoodleInk.Ink;

    /// <summary>The picture of a <see cref="DoodleElementKind.Image"/>.</summary>
    public DoodleImage? Image { get; init; }

    /// <summary>The distance between two text lines' baselines.</summary>
    public double LineHeight => FontSize * 1.25;

    /// <summary>The baseline of a text line: the first sits one font size below the top, the rest a line height apart.</summary>
    /// <param name="line">The 0-based line.</param>
    /// <returns>Its y.</returns>
    public double Baseline(int line) => Bounds.Y + FontSize + (line * LineHeight);
}

/// <summary>When an element is drawn: from <see cref="From"/> to <see cref="To"/> its strokes appear; afterwards it stays.</summary>
/// <param name="Element">The element's id.</param>
/// <param name="From">When drawing starts, from the scene's start.</param>
/// <param name="To">When it is complete.</param>
public sealed record DoodleReveal(string Element, TimeSpan From, TimeSpan To);

/// <summary>
/// One scene of a doodle video, planned by the widget and drawn by an <see cref="Services.IFrameRenderer"/> (M13.2 plan
/// §3 C3). Every scene starts on a clear white board.
/// </summary>
/// <param name="Id">Its id, such as <c>scene-03</c>.</param>
/// <param name="Elements">What is drawn.</param>
/// <param name="Reveals">When each element is drawn; elements without one aren't drawn.</param>
/// <param name="Duration">The scene's length.</param>
public sealed record DoodleScene(string Id, IReadOnlyList<DoodleElement> Elements, IReadOnlyList<DoodleReveal> Reveals, TimeSpan Duration)
{
    /// <summary>The board's width in units.</summary>
    public const double BoardWidth = 1920;

    /// <summary>The board's height in units.</summary>
    public const double BoardHeight = 1080;

    /// <summary>The most elements one scene may hold.</summary>
    public const int MaxElements = 64;

    /// <summary>The most points across all strokes of one scene.</summary>
    public const int MaxPoints = 200_000;

    /// <summary>A short text shown on a card instead of a drawing (a sampled draft's "slide 3 of 10 · 2 skipped"), or null.</summary>
    public string? Card { get; init; }
}

/// <summary>How a scene looks: draft or final.</summary>
/// <param name="Simplified">Fewer points per stroke (drafts).</param>
/// <param name="Hand">Whether a hand follows the pen; a dot when false.</param>
/// <param name="Badge">Text burned into a corner, such as <c>DRAFT · 20 %</c>, or null.</param>
public sealed record DoodleStyle(bool Simplified, bool Hand, string? Badge)
{
    /// <summary>The accent ink's colour, <c>#RRGGBB</c>.</summary>
    public string Accent { get; init; } = "#1F6FEB";

    /// <summary>The font family to letter text with, when installed; else a common sans.</summary>
    public string? Font { get; init; }

    /// <summary>The final look.</summary>
    public static DoodleStyle Final { get; } = new(false, true, null);
}
