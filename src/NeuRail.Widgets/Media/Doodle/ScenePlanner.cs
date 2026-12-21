using System.Globalization;
using System.Text.RegularExpressions;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering.Doodle;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Validation;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Media.Doodle;

/// <summary>One part of a scene to draw: the slide's title, a point, a chart, a table, a picture, or a doodle.</summary>
/// <param name="Id">Its id: the manifest element's id, or <c>show</c>, <c>caption</c>, <c>points</c>.</param>
/// <param name="Type">title, text, bullet, chart, table, image, doodle or show.</param>
internal sealed record ScenePart(string Id, string Type)
{
    /// <summary>Its text (title, point, SHOW phrase).</summary>
    public string? Text { get; init; }

    /// <summary>The manifest element, when it comes from one.</summary>
    public DeckElement? Element { get; init; }

    /// <summary>The chart's data.</summary>
    public ChartSpec? Chart { get; init; }

    /// <summary>The table's data.</summary>
    public DeckTable? Table { get; init; }

    /// <summary>The picture.</summary>
    public DoodleImage? Picture { get; init; }

    /// <summary>The doodle's name from <see cref="DoodleLibrary"/>.</summary>
    public string? Doodle { get; init; }

    /// <summary>The words the narration may use for it, lower-case, for matching beats.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];
}

/// <summary>One beat with what it draws.</summary>
/// <param name="Beat">The beat.</param>
/// <param name="Draw">The parts drawn during it, in order.</param>
/// <param name="Target">The part it points at, or null.</param>
internal sealed record BeatPlan(PlannedBeat Beat, IReadOnlyList<string> Draw, string? Target);

/// <summary>A scene planned in space: its parts, its beats and its elements, before timing.</summary>
/// <param name="Scene">The scene.</param>
/// <param name="Beats">Its beats with what each draws.</param>
/// <param name="Elements">Its elements, ids matching the parts.</param>
internal sealed record SceneDraft(PlannedScene Scene, IReadOnlyList<BeatPlan> Beats, IReadOnlyList<DoodleElement> Elements);

/// <summary>
/// Plans a scene on the board (M13.2 plan §5): the slide's parts in reading order, each beat matched to the part it
/// talks about (explicit ON, else word overlap, else the previous part; each match an inference the user can correct),
/// at most 7 drawn parts (trailing points grouped, FCH8306), the layout from the manifest's bounds or a fixed one, and
/// each part's strokes: hand-lettered text, charts redrawn from the package's rows in the order the narration names
/// their categories, pivots reduced, pictures fading in, a doodle for SHOW.
/// </summary>
/// <param name="reader">Reads the package's rows and pictures.</param>
/// <param name="findings">Collects issues and inferences.</param>
/// <param name="simplified">Whether strokes are simplified (drafts).</param>
internal sealed partial class ScenePlanner(DeckReader? reader, DeckFindings findings, bool simplified)
{
    /// <summary>The most drawn parts per scene before trailing points are grouped.</summary>
    public const int MaxParts = 7;

    /// <summary>The kind of a beat-match inference.</summary>
    public const string MatchKind = "beat-match";

    /// <summary>The version of the planning rules: raise it when the same inputs plan differently.</summary>
    public const int Version = 1;

    private HashSet<string> _grouped = new(StringComparer.Ordinal);

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "this", "that", "these", "those", "from", "into", "our", "are", "was", "were", "has",
        "have", "had", "its", "it's", "you", "your", "their", "they", "them", "than", "then", "there", "here", "what", "which",
        "who", "will", "would", "can", "could", "should", "all", "any", "each", "every", "not", "but", "also", "just", "very",
        "over", "under", "about", "after", "before", "more", "most", "less", "one", "two", "three", "per", "via", "now",
    };

    /// <summary>Plans a scene.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="deckTitle">The deck's title, lettered on an intro without SHOW.</param>
    /// <param name="cancellationToken">Cancels reading the package.</param>
    /// <returns>The draft.</returns>
    public async Task<SceneDraft> PlanAsync(PlannedScene scene, string deckTitle, CancellationToken cancellationToken)
    {
        var parts = scene.Kind == SceneKind.Slide ? await SlidePartsAsync(scene, cancellationToken) : BookendParts(scene, deckTitle);
        parts = Group(scene, parts);
        var beats = Beats(scene, parts);
        var boxes = Layout(scene, parts);
        var order = MentionOrder(scene);
        var elements = parts.Select(part => DoodleShapes.Element(part, boxes[part.Id], order, simplified)).ToList();
        return new SceneDraft(scene, beats, elements);
    }

    // The slide's parts in reading order: title, points, charts and tables, pictures; then a doodle for SHOW.
    private async Task<List<ScenePart>> SlidePartsAsync(PlannedScene scene, CancellationToken cancellationToken)
    {
        var slide = scene.Source!;
        var parts = new List<ScenePart>();
        foreach (var element in slide.Elements.Where(element => element.Type is "text" or "title"))
        {
            parts.Add(new ScenePart(element.Id, "title") { Element = element, Text = element.Text ?? slide.Title, Words = Words(element.Text ?? slide.Title) });
        }

        if (parts.Count == 0)
        {
            parts.Add(new ScenePart("title", "title") { Text = slide.Title, Words = Words(slide.Title) });
        }

        foreach (var element in slide.Elements.Where(element => element.Type == "bullet"))
        {
            parts.Add(new ScenePart(element.Id, "bullet") { Element = element, Text = element.Text ?? string.Empty, Words = Words(element.Text) });
        }

        foreach (var element in slide.Elements.Where(element => element.Type is "chart" or "table"))
        {
            var categories = element.Categories ?? [];
            var words = Words(string.Join(' ', categories)).Concat(element.Type == "chart" ? ["chart", "graph", "bars", "bar"] : ["table"]).ToList();
            if (element.Type == "chart")
            {
                var chart = reader is null ? null : await reader.ChartAsync(element, cancellationToken);
                parts.Add(new ScenePart(element.Id, "chart") { Element = element, Chart = chart ?? Fallback(element), Words = words });
            }
            else
            {
                var table = reader is null ? null : await reader.TableAsync(element, cancellationToken);
                parts.Add(Reduce(scene, element, table, words));
            }
        }

        foreach (var element in slide.Elements.Where(element => element.Type == "image"))
        {
            var picture = reader is null ? null : await reader.PictureAsync(element, cancellationToken);
            parts.Add(picture is { } found
                ? new ScenePart(element.Id, "image") { Element = element, Picture = new DoodleImage(found.MediaType, found.Content), Words = Words(element.Id) }
                : new ScenePart(element.Id, "show") { Element = element, Text = element.Id, Words = Words(element.Id) });
        }

        if (scene.Show is { } show)
        {
            if (DoodleLibrary.Pick(show) is { } doodle)
            {
                parts.Add(new ScenePart("show", "doodle") { Doodle = doodle, Text = show, Words = Words(show) });
            }
            else
            {
                findings.Info(scene.Slide ?? 0, IssueCodes.DoodleLettered, $"Slide {scene.Slide}: no doodle fits \"{Cut(show)}\", so the slide is drawn without one.", "Name a simple thing to draw in SHOW, such as an arrow up, a clock, a parcel or a cloud.");
            }
        }

        return parts;
    }

    // An intro, outro or extra scene: a doodle for SHOW when one fits, and the SHOW phrase or title lettered.
    private List<ScenePart> BookendParts(PlannedScene scene, string deckTitle)
    {
        var parts = new List<ScenePart>();
        var text = scene.Show ?? (scene.Kind == SceneKind.Intro ? deckTitle : scene.Title);
        if (scene.Show is { } show)
        {
            if (DoodleLibrary.Pick(show) is { } doodle)
            {
                parts.Add(new ScenePart("show", "doodle") { Doodle = doodle, Text = show, Words = Words(show) });
                text = scene.Kind == SceneKind.Extra ? scene.Title : show;
            }
            else
            {
                findings.Info(scene.Slide ?? 0, IssueCodes.DoodleLettered, $"{Name(scene)}: no doodle fits \"{Cut(show)}\", so the phrase is lettered instead.", "Name a simple thing to draw in SHOW, such as an arrow up, a clock, a parcel or a cloud.");
            }
        }

        parts.Insert(0, new ScenePart("caption", "text") { Text = text, Words = Words(text) });
        return parts;
    }

    // Above 7 drawn parts, the trailing points become one part drawn together (FCH8306).
    private List<ScenePart> Group(PlannedScene scene, List<ScenePart> parts)
    {
        _grouped = new HashSet<string>(StringComparer.Ordinal);
        if (parts.Count <= MaxParts)
        {
            return parts;
        }

        var bullets = parts.Where(part => part.Type == "bullet").ToList();
        var keep = Math.Max(0, bullets.Count - (parts.Count - MaxParts) - 1);
        if (bullets.Count - keep < 2)
        {
            return [.. parts.Take(MaxParts)];
        }

        var grouped = bullets.Skip(keep).ToList();
        var group = new ScenePart("points", "bullet")
        {
            Text = string.Join("\n", grouped.Select(part => part.Text)),
            Words = [.. grouped.SelectMany(part => part.Words)],
        };
        findings.Warning(scene.Slide ?? 0, IssueCodes.ElementsGrouped, $"{Name(scene)}: more than {MaxParts} things to draw, so {string.Join(", ", grouped.Select(part => part.Id))} are drawn together.", "Split the slide, or keep it as it is: the video stays readable.");
        var result = new List<ScenePart>();
        foreach (var part in parts)
        {
            if (grouped.Contains(part))
            {
                if (part == grouped[0])
                {
                    result.Add(group);
                }
            }
            else
            {
                result.Add(part);
            }
        }

        _grouped = grouped.Select(part => part.Id).ToHashSet(StringComparer.Ordinal);
        return result;
    }

    // Each beat's part: its ON, else for a single passage split into sentences the part with the most shared words, else
    // the previous part. The title is drawn on the first beat; parts no beat names are drawn on the last.
    private List<BeatPlan> Beats(PlannedScene scene, List<ScenePart> parts)
    {
        var beats = scene.SplitSentences ? [.. Sentences(scene.Beats[0])] : scene.Beats.ToList();
        var plans = new List<BeatPlan>();
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        string? previous = parts.FirstOrDefault()?.Id;
        for (var index = 0; index < beats.Count; index++)
        {
            var beat = beats[index];
            var target = scene.SplitSentences ? Match(scene, index + 1, beat, parts, previous) : Resolve(scene, index + 1, beat.On, parts, previous);
            var draw = new List<string>();
            if (index == 0 && parts.FirstOrDefault() is { } first && first.Type is "title" or "text")
            {
                draw.Add(first.Id);
            }

            if (target is not null && !draw.Contains(target))
            {
                draw.Add(target);
            }

            draw.RemoveAll(id => !drawn.Add(id));
            plans.Add(new BeatPlan(beat, draw, target));
            previous = target ?? previous;
        }

        var rest = parts.Select(part => part.Id).Where(id => !drawn.Contains(id)).ToList();
        if (plans.Count == 0)
        {
            plans.Add(new BeatPlan(new PlannedBeat(null, string.Empty), rest, null));
        }
        else if (rest.Count > 0)
        {
            plans[^1] = plans[^1] with { Draw = [.. plans[^1].Draw, .. rest] };
        }

        return plans;
    }

    // An explicit ON: the part with that id (a chart's category keeps the chart), or a grouped point's group; FCH8308 when the slide has none.
    private string? Resolve(PlannedScene scene, int number, string? on, List<ScenePart> parts, string? previous)
    {
        if (string.IsNullOrWhiteSpace(on))
        {
            return previous;
        }

        // The manifest writes ids (chart1, chart1>Q3); a storyboard writes references (chart › Q3).
        var id = on.Split('>', 2)[0].Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (!parts.Any(part => string.Equals(part.Id, id, StringComparison.OrdinalIgnoreCase)) && ElementRef.TryParse(on, out var reference, out _))
        {
            id = reference!.ElementId;
        }

        if (parts.FirstOrDefault(part => string.Equals(part.Id, id, StringComparison.OrdinalIgnoreCase)) is { } found)
        {
            return found.Id;
        }

        if (_grouped.Contains(id))
        {
            return "points";
        }

        findings.Warning(scene.Slide ?? 0, IssueCodes.BeatTargetMissing, $"{Name(scene)}, beat {number}: it points at \"{on}\", which the slide doesn't have; the previous drawing stays on screen.", $"Point it at one of: {string.Join(", ", parts.Select(part => part.Id))}.");
        return previous;
    }

    // A sentence's part by shared words, kept as an inference (subject scene-03.beat-2) the Decisions tab can correct.
    private string? Match(PlannedScene scene, int number, PlannedBeat beat, List<ScenePart> parts, string? previous)
    {
        var said = Words(beat.Spoken).ToHashSet(StringComparer.Ordinal);
        var scored = parts.Select((part, order) => (part, order, score: part.Words.Count == 0 ? 0 : part.Words.Distinct().Count(said.Contains) / Math.Sqrt(part.Words.Distinct().Count())))
            .OrderByDescending(entry => entry.score).ThenBy(entry => entry.order).ToList();
        var best = scored.FirstOrDefault(entry => entry.score > 0);
        var answer = best.part?.Id ?? previous;
        var inference = new Inference($"{scene.Id}.beat-{number}", MatchKind, $"Which part of {Name(scene)} does \"{Cut(beat.Spoken)}\" talk about?", answer, "rule:word-overlap@1")
        {
            Confidence = best.part is null ? 0.2 : Math.Round(Math.Min(0.95, 0.4 + (best.score / 2)), 2),
            Alternatives = [.. scored.Where(entry => entry.part.Id != answer).Take(Inference.MaxAlternatives).Select(entry => new InferenceAlternative(entry.part.Id, Math.Round(entry.score, 2)))],
            Evidence = [new InferenceEvidence("notes", Cut(beat.Spoken))],
            Anchor = ArtifactHash.OfText(beat.Spoken + "\n" + string.Join(",", parts.Select(part => part.Id))),
        };
        var resolution = findings.Decide(inference);
        return resolution.Applied is { ReplacesValue: true, Value: { } value } && parts.Any(part => part.Id == value) ? value : answer;
    }

    // Boxes on the board: the manifest's bounds when every part has them, else a fixed layout by kind.
    private static Dictionary<string, DoodleBox> Layout(PlannedScene scene, List<ScenePart> parts)
    {
        const double W = DoodleScene.BoardWidth, H = DoodleScene.BoardHeight, Margin = 96;
        var boxes = new Dictionary<string, DoodleBox>(StringComparer.Ordinal);
        if (scene.Kind != SceneKind.Slide)
        {
            var doodle = parts.Any(part => part.Type == "doodle");
            foreach (var part in parts)
            {
                boxes[part.Id] = part.Type == "doodle" ? new DoodleBox((W - 420) / 2, 120, 420, 420)
                    : doodle ? new DoodleBox(Margin, 600, W - (2 * Margin), 360) : new DoodleBox(Margin, 300, W - (2 * Margin), 480);
            }

            return boxes;
        }

        var drawn = parts.Where(part => part.Type != "doodle").ToList();
        if (drawn.All(part => part.Element?.Bounds is not null) && drawn.Count > 0)
        {
            foreach (var part in drawn)
            {
                var b = part.Element!.Bounds!;
                boxes[part.Id] = new DoodleBox(Clamp(b.X) * W, Clamp(b.Y) * H, Clamp(b.W) * W, Clamp(b.H) * H);
            }
        }
        else
        {
            var visuals = drawn.Where(part => part.Type is "chart" or "table" or "image" or "show").ToList();
            var bullets = drawn.Where(part => part.Type == "bullet").ToList();
            foreach (var part in drawn.Where(part => part.Type is "title" or "text"))
            {
                boxes[part.Id] = new DoodleBox(Margin, 48, W - (2 * Margin) - 220, 150);
            }

            double top = 240, bottom = H - 72;
            var visualWidth = bullets.Count == 0 ? W - (2 * Margin) : 1040;
            for (var i = 0; i < visuals.Count; i++)
            {
                var height = (bottom - top) / visuals.Count;
                boxes[visuals[i].Id] = new DoodleBox(Margin, top + (i * height), visualWidth, height - 24);
            }

            var left = visuals.Count == 0 ? Margin : Margin + visualWidth + 56;
            for (var i = 0; i < bullets.Count; i++)
            {
                var height = Math.Min(170, (bottom - top) / bullets.Count);
                boxes[bullets[i].Id] = new DoodleBox(left, top + (i * height), W - Margin - left, height - 12);
            }
        }

        foreach (var part in parts.Where(part => part.Type == "doodle"))
        {
            boxes[part.Id] = new DoodleBox(W - Margin - 190, 30, 190, 190);
        }

        return boxes;
    }

    // Categories in the order the narration first names them (bars and slices are drawn in that order).
    private static List<string> MentionOrder(PlannedScene scene)
    {
        var said = string.Join(' ', scene.Beats.Select(beat => beat.Spoken)).ToLowerInvariant();
        var categories = scene.Source?.Elements.SelectMany(element => element.Categories ?? []).Distinct().ToList() ?? [];
        return [.. categories.Select(category => (category, at: said.IndexOf(category.ToLowerInvariant(), StringComparison.Ordinal)))
            .Where(entry => entry.at >= 0 && entry.category.Length > 0).OrderBy(entry => entry.at).Select(entry => entry.category)];
    }

    // A pivot or table reduced to the rows the key message names, else totals as bars (FCH8312).
    private ScenePart Reduce(PlannedScene scene, DeckElement element, DeckTable? table, List<string> words)
    {
        if (table is null || table.Header.Count == 0)
        {
            return new ScenePart(element.Id, "show") { Element = element, Text = "Table", Words = words };
        }

        var message = (scene.Source?.KeyMessage ?? string.Empty).ToLowerInvariant();
        var named = table.Rows.Where(row => row.Count > 0 && row[0].Length > 1 && message.Contains(row[0].ToLowerInvariant(), StringComparison.Ordinal)).Take(4).ToList();
        if (named.Count > 0)
        {
            findings.Info(scene.Slide ?? 0, IssueCodes.PivotReduced, $"Slide {scene.Slide}: the table is drawn as the {named.Count} row{(named.Count == 1 ? string.Empty : "s")} the key message names.", "Name the rows that matter in KEY MESSAGE.");
            return new ScenePart(element.Id, "table") { Element = element, Table = new DeckTable([.. table.Header.Take(4)], [.. named.Select(row => (IReadOnlyList<string>)[.. row.Take(4)])]), Words = words };
        }

        var labels = new List<string>();
        var totals = new List<decimal?>();
        foreach (var row in table.Rows.Where(row => row.Count > 1 && !row[0].Contains("total", StringComparison.OrdinalIgnoreCase)).Take(8))
        {
            var numbers = row.Skip(1).Select(cell => decimal.TryParse(cell.Replace(",", string.Empty, StringComparison.Ordinal).TrimStart('$', '€', '£'), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : (decimal?)null).ToList();
            labels.Add(row[0]);
            totals.Add(numbers.Any(n => n is not null) ? numbers.Sum(n => n ?? 0) : null);
        }

        findings.Info(scene.Slide ?? 0, IssueCodes.PivotReduced, $"Slide {scene.Slide}: the table is drawn as a bar chart of its row totals.", "Name the rows that matter in KEY MESSAGE to draw those cells instead.");
        var chart = new ChartSpec(ChartKind.Bar, string.Empty, string.Empty, "Total", labels, [new ChartSeries("Total", totals)]);
        return new ScenePart(element.Id, "chart") { Element = element with { ChartType = "column", Categories = labels }, Chart = chart, Words = words };
    }

    private static ChartSpec Fallback(DeckElement element) =>
        new(ChartKind.Bar, string.Empty, string.Empty, string.Empty, element.Categories ?? [], [new ChartSeries(string.Empty, [.. (element.Categories ?? []).Select((_, i) => (decimal?)(i + 1))])]);

    // A single passage split into sentences: each becomes a beat on no element (matched afterwards).
    private static IEnumerable<PlannedBeat> Sentences(PlannedBeat beat) =>
        SentencePattern().Split(beat.Spoken).Select(sentence => sentence.Trim()).Where(sentence => sentence.Length > 0)
            .Select(sentence => new PlannedBeat(null, sentence) { Highlight = beat.Highlight });

    /// <summary>The words of a text used for matching: lower-case, at least three letters, without common words.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The words.</returns>
    internal static List<string> Words(string? text) =>
        string.IsNullOrWhiteSpace(text) ? [] : [.. WordPattern().Matches(text.ToLowerInvariant()).Select(match => match.Value).Where(word => word.Length >= 3 && !StopWords.Contains(word))
            .Select(word => word.Length > 4 && word.EndsWith('s') ? word[..^1] : word)];

    private static string Name(PlannedScene scene) => scene.Kind switch
    {
        SceneKind.Slide => $"Slide {scene.Slide}",
        SceneKind.Intro => "The intro",
        SceneKind.Outro => "The outro",
        _ => $"The scene \"{scene.Title}\"",
    };

    private static double Clamp(double value) => Math.Clamp(value, 0, 1);

    private static string Cut(string text) => text.Length > 80 ? text[..80] + "…" : text;

    [GeneratedRegex(@"(?<=[.!?])\s+(?=[A-Z0-9“""'])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SentencePattern();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'’-]*", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex WordPattern();
}
