namespace NeuRail.Core.Storyboards;

/// <summary>The labels the storyboard grammar knows (DEC-085, plan G1 and G16).</summary>
public static class StoryboardLabels
{
    /// <summary>The slide's layout.</summary>
    public const string Layout = "LAYOUT";

    /// <summary>The slide's one sentence, its headline.</summary>
    public const string KeyMessage = "KEY MESSAGE";

    /// <summary>The slide's points.</summary>
    public const string Content = "CONTENT";

    /// <summary>The chart in plain words.</summary>
    public const string Chart = "CHART";

    /// <summary>A data reference.</summary>
    public const string Data = "DATA";

    /// <summary>The column two sources share.</summary>
    public const string MatchOn = "MATCH ON";

    /// <summary>A picture on the slide.</summary>
    public const string Image = "IMAGE";

    /// <summary>How far to reduce a redrawn picture.</summary>
    public const string Simplify = "SIMPLIFY";

    /// <summary>Opens the speaker notes.</summary>
    public const string Notes = "NOTES";

    /// <summary>Opens the video hints.</summary>
    public const string Video = "VIDEO";

    /// <summary>What is said.</summary>
    public const string Say = "SAY";

    /// <summary>The element a beat points at.</summary>
    public const string On = "ON";

    /// <summary>What the video draws.</summary>
    public const string Show = "SHOW";

    /// <summary>Words to emphasize.</summary>
    public const string Highlight = "HIGHLIGHT";

    /// <summary>Special video instructions (M13.2 reads their values).</summary>
    public const string Special = "SPECIAL";

    /// <summary>The labels of a SLIDE block.</summary>
    public static IReadOnlySet<string> Slide { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Layout, KeyMessage, Content, Chart, Data, MatchOn, Image, Simplify, Notes, Video, Say, Show, Highlight, Special,
    };

    /// <summary>The labels of a BEAT.</summary>
    public static IReadOnlySet<string> Beat { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { On, Say, Show, Highlight, Special };

    /// <summary>The labels of a SCENE block.</summary>
    public static IReadOnlySet<string> Scene { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Say, Show, Highlight, Special, Layout, KeyMessage };

    /// <summary>The header labels of a presentation storyboard (any case); a VIDEO or NARRATION header keeps any label.</summary>
    public static IReadOnlySet<string> Header { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Title", "Audience", "Tone", "Slides", "Key message", "Language",
    };
}

/// <summary>The sizes a storyboard may have.</summary>
public static class StoryboardLimits
{
    /// <summary>The most characters a storyboard holds.</summary>
    public const int MaxCharacters = 1_000_000;

    /// <summary>The most slide and scene blocks.</summary>
    public const int MaxBlocks = 300;

    /// <summary>The most beats on one slide.</summary>
    public const int MaxBeats = 50;

    /// <summary>The most characters of one field.</summary>
    public const int MaxFieldCharacters = 20_000;

    /// <summary>The most issues one read reports.</summary>
    public const int MaxIssues = 200;
}
