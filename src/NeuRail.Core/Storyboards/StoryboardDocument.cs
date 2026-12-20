namespace NeuRail.Core.Storyboards;

/// <summary>Which widget a storyboard is written for: its header's first word (DEC-085).</summary>
public enum StoryboardKind
{
    /// <summary>A presentation storyboard (<c>PRESENTATION</c>), read by the Presentation widget; also the default.</summary>
    Presentation,

    /// <summary>A video storyboard (<c>VIDEO</c>), read by Doodle Video.</summary>
    Video,

    /// <summary>Narration notes (<c>NARRATION</c>), read by Audio Narration.</summary>
    Narration,
}

/// <summary>A labelled field of a storyboard: <c>KEY MESSAGE: Q3 beat target by 12%.</c></summary>
/// <param name="Label">The label as NeuRail knows it (upper case for block fields, as written for header fields).</param>
/// <param name="Text">The text, with continuation lines joined.</param>
/// <param name="Line">The 1-based line the label is on.</param>
public sealed record StoryboardField(string Label, string Text, int Line);

/// <summary>A short name for a file, from SOURCES or IMAGES: <c>Sales = Sales_Ops_2026.xlsx</c>.</summary>
/// <param name="Alias">The short name slides use.</param>
/// <param name="FileName">The file's name in the widget's folder.</param>
/// <param name="Line">The 1-based line.</param>
public sealed record StoryboardAlias(string Alias, string FileName, int Line);

/// <summary>A line of a CONTENT field.</summary>
/// <param name="Text">The text without its dash.</param>
/// <param name="Level">0 for a plain line, 1 for a bullet, 2 for an indented sub-bullet.</param>
/// <param name="Line">The 1-based line.</param>
public sealed record ContentLine(string Text, int Level, int Line);

/// <summary>How an IMAGE is shown on its slide.</summary>
public enum ImageTreatment
{
    /// <summary>Placed as given, cropped to fit.</summary>
    Keep,

    /// <summary>Read and rebuilt from native shapes (SIMPLIFY says how far).</summary>
    Redraw,
}

/// <summary>Where an IMAGE goes on its slide.</summary>
public enum ImagePosition
{
    /// <summary>Not given: the layout decides.</summary>
    Auto,

    /// <summary>The left half.</summary>
    Left,

    /// <summary>The right half.</summary>
    Right,

    /// <summary>The whole content area.</summary>
    Full,

    /// <summary>Behind the slide's text.</summary>
    Background,

    /// <summary>Centred in the content area.</summary>
    Centre,
}

/// <summary>An IMAGE line: <c>IMAGE: warehouse, right, Keep</c>.</summary>
/// <param name="Alias">The image's short name from IMAGES (or a pasted picture's caption).</param>
/// <param name="Position">Where it goes.</param>
/// <param name="Treatment">Keep or Redraw.</param>
/// <param name="Line">The 1-based line.</param>
public sealed record StoryboardImage(string Alias, ImagePosition Position, ImageTreatment Treatment, int Line);

/// <summary>A beat of a slide's notes: one part of the slide and what is said while it appears.</summary>
/// <param name="Number">The beat's number as written.</param>
/// <param name="On">The element it points at, or null when the widget picks it.</param>
/// <param name="Say">What is said.</param>
/// <param name="Fields">Its other fields (HIGHLIGHT, SHOW, SPECIAL, …).</param>
/// <param name="Line">The 1-based line of <c>BEAT n</c>.</param>
public sealed record StoryboardBeat(int Number, ElementRef? On, string Say, IReadOnlyList<StoryboardField> Fields, int Line)
{
    /// <summary>The HIGHLIGHT text, or null.</summary>
    public string? Highlight => StoryboardFields.Find(Fields, StoryboardLabels.Highlight);
}

/// <summary>A slide's NOTES: one SAY passage, or beats.</summary>
/// <param name="Say">The single passage, or null.</param>
/// <param name="Beats">The beats in document order.</param>
/// <param name="Line">The 1-based line of <c>NOTES:</c>.</param>
public sealed record StoryboardNotes(string? Say, IReadOnlyList<StoryboardBeat> Beats, int Line);

/// <summary>A slide's VIDEO hints (SHOW, HIGHLIGHT, SPECIAL), read only by Doodle Video.</summary>
/// <param name="Fields">The hint fields.</param>
public sealed record StoryboardVideoHints(IReadOnlyList<StoryboardField> Fields)
{
    /// <summary>The SHOW text, or null.</summary>
    public string? Show => StoryboardFields.Find(Fields, StoryboardLabels.Show);

    /// <summary>The HIGHLIGHT text, or null.</summary>
    public string? Highlight => StoryboardFields.Find(Fields, StoryboardLabels.Highlight);

    /// <summary>The SPECIAL text, or null (M13.2 reads its values).</summary>
    public string? Special => StoryboardFields.Find(Fields, StoryboardLabels.Special);
}

/// <summary>A SLIDE block.</summary>
/// <param name="Number">The slide's number as written; it sets the order.</param>
/// <param name="Title">The short name after the dash, or empty.</param>
/// <param name="Line">The 1-based line of <c>SLIDE n</c>.</param>
public sealed record StoryboardSlide(int Number, string Title, int Line)
{
    /// <summary>The optional stable id written as <c>{#id}</c> after the title.</summary>
    public string? Anchor { get; init; }

    /// <summary>Every field of the block in order, the known and the unknown ones (not NOTES, VIDEO, DATA, IMAGE or CONTENT).</summary>
    public IReadOnlyList<StoryboardField> Fields { get; init; } = [];

    /// <summary>The CONTENT lines.</summary>
    public IReadOnlyList<ContentLine> Content { get; init; } = [];

    /// <summary>The DATA references, one per line.</summary>
    public IReadOnlyList<DataRef> Data { get; init; } = [];

    /// <summary>The IMAGE lines.</summary>
    public IReadOnlyList<StoryboardImage> Images { get; init; } = [];

    /// <summary>The NOTES, or null when the slide has none.</summary>
    public StoryboardNotes? Notes { get; init; }

    /// <summary>The VIDEO hints, or null.</summary>
    public StoryboardVideoHints? Video { get; init; }

    /// <summary>The LAYOUT, or null.</summary>
    public string? Layout => StoryboardFields.Find(Fields, StoryboardLabels.Layout);

    /// <summary>The KEY MESSAGE, or null.</summary>
    public string? KeyMessage => StoryboardFields.Find(Fields, StoryboardLabels.KeyMessage);

    /// <summary>The CHART text, or null.</summary>
    public string? Chart => StoryboardFields.Find(Fields, StoryboardLabels.Chart);

    /// <summary>The MATCH ON text, or null.</summary>
    public string? MatchOn => StoryboardFields.Find(Fields, StoryboardLabels.MatchOn);

    /// <summary>The SIMPLIFY text, or null.</summary>
    public string? Simplify => StoryboardFields.Find(Fields, StoryboardLabels.Simplify);

    /// <summary>The field with a label, or null.</summary>
    /// <param name="label">The label, any case.</param>
    /// <returns>The field's text.</returns>
    public string? Field(string label) => StoryboardFields.Find(Fields, label);
}

/// <summary>Where a SCENE goes relative to its slide.</summary>
public enum ScenePlacement
{
    /// <summary>After the slide.</summary>
    After,

    /// <summary>Before the slide.</summary>
    Before,
}

/// <summary>A SCENE block of a video storyboard: <c>SCENE after SLIDE 8 – Customer story</c>.</summary>
/// <param name="Placement">Before or after the slide.</param>
/// <param name="Slide">The slide's number.</param>
/// <param name="Title">The short name, or empty.</param>
/// <param name="Fields">Its fields (SHOW, HIGHLIGHT, SPECIAL, SAY, …).</param>
/// <param name="Line">The 1-based line.</param>
public sealed record StoryboardScene(ScenePlacement Placement, int Slide, string Title, IReadOnlyList<StoryboardField> Fields, int Line)
{
    /// <summary>The SAY text, or null.</summary>
    public string? Say => StoryboardFields.Find(Fields, StoryboardLabels.Say);
}

/// <summary>A storyboard as the parser read it (DEC-085): one model for presentation, video and narration storyboards.</summary>
/// <param name="Kind">The kind from the header's first word.</param>
/// <param name="Header">The header fields by label, the unknown ones too (G16).</param>
/// <param name="Sources">SOURCES: workbook short names.</param>
/// <param name="Images">IMAGES: picture short names.</param>
/// <param name="Slides">The SLIDE blocks in document order.</param>
/// <param name="Scenes">The SCENE blocks in document order.</param>
/// <param name="OpenItems">Lines of a leftover OPEN ITEMS list (an error, FCH8001).</param>
public sealed record StoryboardDocument(
    StoryboardKind Kind,
    IReadOnlyList<StoryboardField> Header,
    IReadOnlyList<StoryboardAlias> Sources,
    IReadOnlyList<StoryboardAlias> Images,
    IReadOnlyList<StoryboardSlide> Slides,
    IReadOnlyList<StoryboardScene> Scenes,
    IReadOnlyList<string> OpenItems)
{
    /// <summary>An empty presentation storyboard.</summary>
    public static StoryboardDocument Empty { get; } = new(StoryboardKind.Presentation, [], [], [], [], [], []);

    /// <summary>The header's Title, or null.</summary>
    public string? Title => Field("Title");

    /// <summary>The header's Audience, or null.</summary>
    public string? Audience => Field("Audience");

    /// <summary>The header's Tone, or null.</summary>
    public string? Tone => Field("Tone");

    /// <summary>The header's Key message, or null.</summary>
    public string? KeyMessage => Field("Key message");

    /// <summary>The header's Language (G6), or null.</summary>
    public string? Language => Field("Language");

    /// <summary>The header's Slides as a number, or null.</summary>
    public int? SlideCount => int.TryParse(Field("Slides"), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) ? count : null;

    /// <summary>A header field by label, ignoring case and spaces at the ends.</summary>
    /// <param name="label">The label.</param>
    /// <returns>The text, or null.</returns>
    public string? Field(string label) => StoryboardFields.Find(Header, label);

    /// <summary>The file a source alias names, or null.</summary>
    /// <param name="alias">The short name, any case.</param>
    /// <returns>The file name.</returns>
    public string? SourceFile(string alias) => Sources.FirstOrDefault(source => string.Equals(source.Alias, alias, StringComparison.OrdinalIgnoreCase))?.FileName;

    /// <summary>The file an image alias names, or null.</summary>
    /// <param name="alias">The short name, any case.</param>
    /// <returns>The file name.</returns>
    public string? ImageFile(string alias) => Images.FirstOrDefault(image => string.Equals(image.Alias, alias, StringComparison.OrdinalIgnoreCase))?.FileName;
}

/// <summary>Finds fields by label.</summary>
internal static class StoryboardFields
{
    public static string? Find(IReadOnlyList<StoryboardField> fields, string label) =>
        fields.FirstOrDefault(field => string.Equals(field.Label, label.Trim(), StringComparison.OrdinalIgnoreCase))?.Text;
}
