using System.Text.RegularExpressions;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>What a scene comes from.</summary>
internal enum SceneKind
{
    /// <summary>A slide of the deck.</summary>
    Slide,

    /// <summary>The video storyboard's Intro.</summary>
    Intro,

    /// <summary>The video storyboard's Outro.</summary>
    Outro,

    /// <summary>A SCENE block of the video storyboard.</summary>
    Extra,
}

/// <summary>One beat as planned: what is said (the spoken text, which the captions show) and what it points at.</summary>
/// <param name="On">The element it points at, such as <c>chart1</c> or <c>chart1&gt;Q3</c>; null for "keep what is on screen".</param>
/// <param name="Spoken">The spoken text.</param>
internal sealed record PlannedBeat(string? On, string Spoken)
{
    /// <summary>Words to underline as they are said.</summary>
    public IReadOnlyList<string> Highlight { get; init; } = [];
}

/// <summary>One scene as planned, before layout and timing.</summary>
/// <param name="Id">Its subject, such as <c>scene-03</c>, <c>scene-intro</c> or <c>scene-08-after-1</c>.</param>
/// <param name="Kind">What it comes from.</param>
/// <param name="Slide">The deck slide it shows or sits next to, or null for the intro and outro.</param>
/// <param name="Title">Its title.</param>
internal sealed record PlannedScene(string Id, SceneKind Kind, int? Slide, string Title)
{
    /// <summary>The deck slide it shows, for <see cref="SceneKind.Slide"/>.</summary>
    public DeckSlide? Source { get; init; }

    /// <summary>Its beats, in order.</summary>
    public IReadOnlyList<PlannedBeat> Beats { get; init; } = [];

    /// <summary>Its SPECIAL instructions, merged first-wins.</summary>
    public SpecialInstructions Special { get; init; } = SpecialInstructions.None;

    /// <summary>What to draw (SHOW), or null.</summary>
    public string? Show { get; init; }

    /// <summary>What to stress (HIGHLIGHT), or null.</summary>
    public string? Highlight { get; init; }

    /// <summary>Whether the notes were a single passage that the beat planner splits into sentences.</summary>
    public bool SplitSentences { get; init; }

    /// <summary>Its kind for Smart sampling: intro, title, chart, pivot, image, bullets or scene.</summary>
    public string SampleKind => Kind switch
    {
        SceneKind.Intro => "intro",
        SceneKind.Outro => "outro",
        SceneKind.Extra => "scene",
        _ when Source is null => "scene",
        _ when Source.Elements.Any(element => element.ChartType == "pivotTable") => "pivot",
        _ when Source.Elements.Any(element => element.Type == "chart") => "chart",
        _ when Source.Elements.Any(element => element.Type == "table") => "table",
        _ when Source.Elements.Any(element => element.Type == "image") => "image",
        _ when Source.Elements.Any(element => element.Type == "bullet") => "bullets",
        _ => "title",
    };
}

/// <summary>
/// Builds a doodle video's scene list (spec "Building the scene list", M13.2 plan §5): one scene per slide in order, the
/// video storyboard's Intro first and Outro last, SCENE blocks before or after their slide, Skip in video dropping a
/// slide; instructions merge first-wins: video storyboard, the slide's VIDEO hints, notes and beats, rules.
/// </summary>
/// <param name="findings">Collects issues.</param>
internal sealed partial class SceneListBuilder(DeckFindings findings)
{
    /// <summary>The most scenes one video may hold.</summary>
    public const int MaxScenes = 400;

    /// <summary>Builds the scenes.</summary>
    /// <param name="manifest">The deck's manifest.</param>
    /// <param name="video">The video storyboard, or null.</param>
    /// <param name="header">The video storyboard's header.</param>
    /// <returns>The scenes, in order.</returns>
    public List<PlannedScene> Build(DeckManifest manifest, StoryboardDocument? video, VideoHeader header)
    {
        var language = manifest.Deck.Language;
        var numbers = manifest.Slides.Select(slide => slide.Number).ToHashSet();
        var videoSlides = new Dictionary<int, StoryboardSlide>();
        foreach (var slide in video?.Slides ?? [])
        {
            if (!numbers.Contains(slide.Number))
            {
                findings.Error(slide.Number, IssueCodes.VideoSlideMissing, $"Line {slide.Line}: the video storyboard names slide {slide.Number}, which the deck doesn't have.", $"Use one of the deck's slide numbers ({Numbers(numbers)}), or remove the block.");
                continue;
            }

            videoSlides[slide.Number] = slide;
        }

        var extras = new List<StoryboardScene>();
        foreach (var scene in video?.Scenes ?? [])
        {
            if (!numbers.Contains(scene.Slide))
            {
                findings.Error(scene.Slide, IssueCodes.VideoSlideMissing, $"Line {scene.Line}: SCENE {(scene.Placement == ScenePlacement.Before ? "before" : "after")} SLIDE {scene.Slide} names a slide the deck doesn't have.", $"Use one of the deck's slide numbers ({Numbers(numbers)}).");
                continue;
            }

            extras.Add(scene);
        }

        var scenes = new List<PlannedScene>();
        if (header.Intro is { } intro)
        {
            scenes.Add(Bookend("scene-intro", SceneKind.Intro, "Intro", intro, language));
        }

        foreach (var slide in manifest.Slides)
        {
            videoSlides.TryGetValue(slide.Number, out var told);
            scenes.AddRange(Extras(extras, slide.Number, ScenePlacement.Before, language));
            var special = Specials(told?.Video?.Fields ?? [], slide.Number).Over(Specials(slide.Video?.Special.Select(text => (text, 0)) ?? [], slide.Number));
            if (!special.Skip)
            {
                scenes.Add(SlideScene(slide, told, special));
            }

            scenes.AddRange(Extras(extras, slide.Number, ScenePlacement.After, language));
        }

        if (header.Outro is { } outro)
        {
            scenes.Add(Bookend("scene-outro", SceneKind.Outro, "Outro", outro, language));
        }

        return scenes.Count > MaxScenes ? scenes[..MaxScenes] : scenes;
    }

    /// <summary>Splits an Intro or Outro line into what is said (the quoted part) and what is shown (the rest).</summary>
    /// <param name="text">The line, such as <c>A 10-second hook – "What if every order reached the ERP in seconds?"</c>.</param>
    /// <returns>The quoted text (or null) and the rest (or null).</returns>
    internal static (string? Say, string? Show) SplitBookend(string text)
    {
        if (QuotePattern().Match(text) is not { Success: true } quote)
        {
            return (null, text.Trim());
        }

        var show = (text[..quote.Index] + text[(quote.Index + quote.Length)..]).Trim().Trim('–', '—', '-', ':', ' ');
        return (quote.Groups["say"].Value.Trim(), show.Length == 0 ? null : show);
    }

    private PlannedScene SlideScene(DeckSlide slide, StoryboardSlide? told, SpecialInstructions special)
    {
        var beats = slide.Notes.Beats.Where(beat => beat.Spoken.Length > 0 || beat.Display.Length > 0)
            .Select(beat => new PlannedBeat(beat.On, beat.Spoken.Length > 0 ? beat.Spoken : beat.Display) { Highlight = beat.Highlight ?? [] })
            .ToList();
        return new PlannedScene(Subject(slide.Number), SceneKind.Slide, slide.Number, slide.Title)
        {
            Source = slide,
            Beats = beats,
            Special = special,
            Show = told?.Video?.Show ?? slide.Video?.Show,
            Highlight = told?.Video?.Highlight ?? slide.Video?.Highlight,
            SplitSentences = beats.Count == 1 && beats[0].On is null,
        };
    }

    private IEnumerable<PlannedScene> Extras(List<StoryboardScene> extras, int slide, ScenePlacement placement, string language)
    {
        var index = 0;
        foreach (var scene in extras.Where(scene => scene.Slide == slide && scene.Placement == placement))
        {
            index++;
            var say = scene.Say;
            yield return new PlannedScene($"{Subject(slide)}-{(placement == ScenePlacement.Before ? "before" : "after")}-{index}", SceneKind.Extra, slide, scene.Title.Length > 0 ? scene.Title : "Scene")
            {
                Beats = string.IsNullOrWhiteSpace(say) ? [] : [new PlannedBeat(null, SpokenText.Of(say.Trim(), language))],
                Show = Field(scene, StoryboardLabels.Show),
                Highlight = Field(scene, StoryboardLabels.Highlight),
                Special = Specials([.. scene.Fields.Where(field => field.Label == StoryboardLabels.Special)], slide),
            };
        }
    }

    private static string? Field(StoryboardScene scene, string label) =>
        scene.Fields.FirstOrDefault(field => string.Equals(field.Label, label, StringComparison.OrdinalIgnoreCase))?.Text;

    private static PlannedScene Bookend(string id, SceneKind kind, string title, string text, string language)
    {
        var (say, show) = SplitBookend(text);
        return new PlannedScene(id, kind, null, title)
        {
            Beats = say is null ? [] : [new PlannedBeat(null, SpokenText.Of(say, language))],
            Show = show,
        };
    }

    private SpecialInstructions Specials(IReadOnlyList<StoryboardField> fields, int slide) =>
        Specials(fields.Where(field => field.Label == StoryboardLabels.Special).Select(field => (field.Text, field.Line)), slide);

    private SpecialInstructions Specials(IEnumerable<(string Text, int Line)> values, int slide)
    {
        var special = VideoInstructions.Specials(values);
        foreach (var unknown in special.Unknown)
        {
            findings.Warning(slide, IssueCodes.UnknownSpecial, $"Slide {slide}: \"{Cut(unknown)}\" isn't a SPECIAL instruction NeuRail knows; it is kept as a note and ignored.", "Use Skip in video, Slow down, Pause after, Hold N seconds, Say it like this: word = sound, or No music.");
        }

        return special;
    }

    /// <summary>The subject of a slide's scene, such as <c>scene-03</c>.</summary>
    /// <param name="slide">The slide's number.</param>
    /// <returns>The subject.</returns>
    internal static string Subject(int slide) => ArtifactNames.Slug($"scene-{slide:00}", 20, "scene");

    private static string Numbers(HashSet<int> numbers) => numbers.Count == 0 ? "none" : $"{numbers.Min()}–{numbers.Max()}";

    private static string Cut(string text) => text.Length > 80 ? text[..80] + "…" : text;

    [GeneratedRegex("[\"“](?<say>[^\"”]{1,2000})[\"”]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex QuotePattern();
}
