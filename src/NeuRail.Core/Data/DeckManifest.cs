using System.Text.Json.Serialization;

namespace NeuRail.Core.Data;

/// <summary>
/// The deck package's <c>manifest.json</c> (DEC-086, spec "Hand-off contracts"): what Doodle Video and Audio Narration need
/// that a .pptx can't hold — each slide's elements with ids and positions, the exact data behind each chart, speaker notes
/// as display and spoken text, beats and video hints. Written by Presentation, read by the video and audio widgets.
/// </summary>
/// <param name="Version">The manifest format, <see cref="CurrentVersion"/>.</param>
/// <param name="Deck">The deck as a whole.</param>
/// <param name="Slides">The slides in order.</param>
/// <param name="Warnings">What the deck's run warned about, by slide.</param>
public sealed record DeckManifest(string Version, DeckInfo Deck, IReadOnlyList<DeckSlide> Slides, IReadOnlyList<DeckWarning> Warnings)
{
    /// <summary>The manifest format this version writes.</summary>
    public const string CurrentVersion = "1.0";

    /// <summary>The most slides a manifest holds.</summary>
    public const int MaxSlides = 300;
}

/// <summary>The deck as a whole.</summary>
/// <param name="Title">The deck's title.</param>
/// <param name="Language">The language of its text, such as <c>en-CA</c>.</param>
/// <param name="Tone">The tone the storyboard asked for, such as <c>formal</c>.</param>
/// <param name="Theme">The template's accent colour and font.</param>
public sealed record DeckInfo(string Title, string Language, string? Tone, DeckTheme Theme)
{
    /// <summary>The audience the storyboard names (§12 G6).</summary>
    public string? Audience { get; init; }

    /// <summary>The deck's key message, for a narrated intro (§12 G6).</summary>
    public string? KeyMessage { get; init; }
}

/// <summary>The template's accent colour and body font.</summary>
/// <param name="Accent">The accent colour as <c>#RRGGBB</c>.</param>
/// <param name="Font">The body font's name.</param>
public sealed record DeckTheme(string Accent, string Font);

/// <summary>One slide.</summary>
/// <param name="Number">The slide's place in the deck, from 1.</param>
/// <param name="Title">The headline as shown.</param>
/// <param name="Layout">The layout used: the template's layout name.</param>
/// <param name="Elements">What is on the slide, with ids that ON lines and beats point at.</param>
/// <param name="Notes">The speaker notes.</param>
public sealed record DeckSlide(int Number, string Title, string Layout, IReadOnlyList<DeckElement> Elements, DeckNotes Notes)
{
    /// <summary>The storyboard's KEY MESSAGE.</summary>
    public string? KeyMessage { get; init; }

    /// <summary>The storyboard slide number it came from, when it differs from <see cref="Number"/> (an appendix slide).</summary>
    public int? StoryboardSlide { get; init; }

    /// <summary>The storyboard's video hints for the slide.</summary>
    public DeckVideo? Video { get; init; }

    /// <summary>The DATA lines behind the slide, as written in canonical form.</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>Text the slide shortened (FCH8202): the original, kept here and in the warning, never in the notes (§12 G3).</summary>
    public IReadOnlyList<string> Shortened { get; init; } = [];
}

/// <summary>An element on a slide.</summary>
/// <param name="Id">Its id: <c>title</c>, <c>chart1</c>, <c>table1</c>, <c>point1</c>, an image alias, <c>box1</c>, <c>arrow1</c>.</param>
/// <param name="Type">What it is: <c>text</c>, <c>bullet</c>, <c>chart</c>, <c>table</c>, <c>image</c>, <c>box</c>, <c>arrow</c>.</param>
public sealed record DeckElement(string Id, string Type)
{
    /// <summary>Its text: a title, a bullet, a box label.</summary>
    public string? Text { get; init; }

    /// <summary>For a chart: its kind, as <see cref="DeckChartKind"/> in camel case (<c>clusteredBar</c>).</summary>
    public string? ChartType { get; init; }

    /// <summary>For a chart or table: the package name of its rows, such as <c>s03-chart1</c> (<see cref="DeckPackage.PieceSubject"/>).</summary>
    public string? Data { get; init; }

    /// <summary>For a chart: its categories in order.</summary>
    public IReadOnlyList<string>? Categories { get; init; }

    /// <summary>The categories or rows drawn in the accent colour.</summary>
    public IReadOnlyList<string>? Highlight { get; init; }

    /// <summary>Where it sits, as fractions of the slide (§12 G15).</summary>
    public DeckBounds? Bounds { get; init; }

    /// <summary>For an image: its package name, such as <c>warehouse</c> (<see cref="DeckPackage.PieceSubject"/>).</summary>
    public string? File { get; init; }

    /// <summary>For an arrow: the box id it starts at.</summary>
    public string? From { get; init; }

    /// <summary>For an arrow: the box id it ends at.</summary>
    public string? To { get; init; }
}

/// <summary>A rectangle as fractions of the slide's width and height, from its top left.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="W">Width.</param>
/// <param name="H">Height.</param>
public sealed record DeckBounds(double X, double Y, double W, double H);

/// <summary>A slide's speaker notes.</summary>
/// <param name="Beats">The notes as beats; notes without BEATs are one beat on no element.</param>
/// <param name="Authored">True when the storyboard wrote them (SAY); false when Presentation did.</param>
public sealed record DeckNotes(IReadOnlyList<DeckBeat> Beats, bool Authored)
{
    /// <summary>The notes as one display text, beats joined by a space.</summary>
    [JsonIgnore]
    public string Display => string.Join(' ', Beats.Select(beat => beat.Display).Where(text => text.Length > 0));

    /// <summary>The notes as one spoken text.</summary>
    [JsonIgnore]
    public string Spoken => string.Join(' ', Beats.Select(beat => beat.Spoken).Where(text => text.Length > 0));
}

/// <summary>One beat: what the speaker says while an element is shown.</summary>
/// <param name="On">The element id it points at, such as <c>chart1&gt;Q3</c>; null for the slide as a whole.</param>
/// <param name="Display">The text as written (<c>$1.2M</c>).</param>
/// <param name="Spoken">The text as said (<c>1.2 million dollars</c>).</param>
public sealed record DeckBeat(string? On, string Display, string Spoken)
{
    /// <summary>Words to stress as they are said.</summary>
    public IReadOnlyList<string>? Highlight { get; init; }
}

/// <summary>The storyboard's video hints for a slide.</summary>
public sealed record DeckVideo
{
    /// <summary>What to draw (SHOW).</summary>
    public string? Show { get; init; }

    /// <summary>What to stress (HIGHLIGHT, §12 G4).</summary>
    public string? Highlight { get; init; }

    /// <summary>Special instructions (SPECIAL), as written.</summary>
    public IReadOnlyList<string> Special { get; init; } = [];
}

/// <summary>A warning of the run that built the deck.</summary>
/// <param name="Slide">The slide it is about; 0 for the deck.</param>
/// <param name="Code">The issue code, such as <c>FCH8107</c>.</param>
/// <param name="Message">The message.</param>
public sealed record DeckWarning(int Slide, string Code, string Message);

/// <summary>
/// A chart on a slide (plan §3): its own kinds, over a <see cref="ChartSpec"/>, so the Chart widget's meaning of
/// <see cref="ChartKind.Bar"/> doesn't move.
/// </summary>
public enum DeckChartKind
{
    /// <summary>Vertical bars, one series.</summary>
    Column,

    /// <summary>Horizontal bars, sorted by value.</summary>
    Bar,

    /// <summary>Vertical bars side by side, one per measure (actual vs target).</summary>
    ClusteredBar,

    /// <summary>A line over time.</summary>
    Line,

    /// <summary>Parts of a whole.</summary>
    Pie,

    /// <summary>Parts of a whole, with a hole.</summary>
    Donut,

    /// <summary>Change from one total to another.</summary>
    Waterfall,

    /// <summary>Two dimensions and one measure, as a native table with totals.</summary>
    PivotTable,
}
