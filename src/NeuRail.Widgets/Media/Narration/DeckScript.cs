using System.Text.RegularExpressions;
using NeuRail.Core.Data;
using NeuRail.Widgets.Media.Doodle;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>
/// A deck package's script (spec "From a deck package", M13.3 plan §4): a chapter per slide named by its title. As
/// written reads each slide's spoken notes; Narrated adds an introduction and a bridge where the topic changes; Summary
/// says each slide's key message and, when the budget allows, its first sentence with a number.
/// </summary>
internal static partial class DeckScript
{
    /// <summary>The share of content words two slides share below which the topic changed.</summary>
    public const double TopicOverlap = 0.15;

    /// <summary>The script's chapters.</summary>
    /// <param name="manifest">The deck's manifest.</param>
    /// <param name="slides">The slides to narrate, in order.</param>
    /// <param name="mode">The mode.</param>
    /// <param name="targetMinutes">The target, for Summary.</param>
    /// <param name="language">The language for the spoken form.</param>
    /// <returns>The chapters, numbered from 1.</returns>
    public static List<ScriptChapter> Build(DeckManifest manifest, IReadOnlyList<DeckSlide> slides, NarrationMode mode, double? targetMinutes, string language)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(slides);
        var chapters = new List<ScriptChapter>(slides.Count);
        var figures = mode == NarrationMode.Summary ? Figures(slides, targetMinutes) : null;
        for (var index = 0; index < slides.Count; index++)
        {
            var slide = slides[index];
            var lines = new List<ScriptLine>();
            if (mode == NarrationMode.Narrated && index == 0)
            {
                var intro = new List<string> { NarrationSpeech.Sentence(manifest.Deck.Title) };
                if ((manifest.Deck.KeyMessage ?? slide.KeyMessage) is { Length: > 0 } key)
                {
                    intro.Add(NarrationSpeech.Sentence(key));
                }

                DocumentScript.AddLines(lines, intro, true, language);
            }
            else if (mode == NarrationMode.Narrated && index > 0 && TopicChanged(slides[index - 1], slide))
            {
                lines.Add(Line($"Next: {slide.Title.TrimEnd('.')}.", true, language));
            }

            if (mode == NarrationMode.Summary)
            {
                var summary = new List<string> { NarrationSpeech.Sentence(slide.KeyMessage ?? slide.Title) };
                if (figures!.Contains(slide.Number) && Figure(slide) is { } figure && !Same(figure.Display, summary[0]))
                {
                    summary.Add(figure.Display);
                }

                AddSummary(lines, slide, summary, language);
            }
            else
            {
                var beats = slide.Notes.Beats.Where(beat => beat.Spoken.Trim().Length > 0).ToList();
                if (beats.Count == 0)
                {
                    lines.Add(Line(NarrationSpeech.Sentence(slide.KeyMessage ?? slide.Title), lines.Count == 0, language));
                }

                // Beats are joined into one passage: each beat is its own clip, only the first starts the paragraph.
                for (var beat = 0; beat < beats.Count; beat++)
                {
                    var display = NarrationSpeech.Sentence(beats[beat].Display.Trim().Length > 0 ? beats[beat].Display.Trim() : beats[beat].Spoken.Trim());
                    var spoken = NarrationSpeech.Spoken(NarrationSpeech.Sentence(beats[beat].Spoken.Trim()), language);
                    lines.Add(new ScriptLine(display, spoken, beat == 0));
                }
            }

            chapters.Add(new ScriptChapter(index + 1, slide.Title, Kind(slide, index), lines) { Slide = slide.Number });
        }

        return chapters;
    }

    // The slides whose figure sentence fits the budget: all of them without a target, else as many as fit, in order.
    private static HashSet<int> Figures(IReadOnlyList<DeckSlide> slides, double? targetMinutes)
    {
        var all = slides.Select(slide => slide.Number).ToHashSet();
        if (targetMinutes is not > 0)
        {
            return all;
        }

        var budget = targetMinutes.Value * Shared.SpeechPace.WordsPerMinute;
        double used = slides.Sum(slide => NarrationSpeech.WordCount(slide.KeyMessage ?? slide.Title));
        var kept = new HashSet<int>();
        foreach (var slide in slides)
        {
            if (Figure(slide) is { } figure && used + NarrationSpeech.WordCount(figure.Spoken) <= budget)
            {
                kept.Add(slide.Number);
                used += NarrationSpeech.WordCount(figure.Spoken);
            }
        }

        return kept;
    }

    // The slide's first beat sentence that holds a number.
    private static (string Display, string Spoken)? Figure(DeckSlide slide)
    {
        foreach (var beat in slide.Notes.Beats)
        {
            var display = NarrationSpeech.Sentences(beat.Display.Length > 0 ? beat.Display : beat.Spoken).FirstOrDefault(sentence => DigitPattern().IsMatch(sentence));
            if (display is not null)
            {
                return (NarrationSpeech.Sentence(display), display);
            }
        }

        return null;
    }

    private static void AddSummary(List<ScriptLine> lines, DeckSlide slide, List<string> sentences, string language) =>
        DocumentScript.AddLines(lines, sentences, true, language);

    // The topic changed: a section slide, or titles and key messages sharing under 15 % of their content words.
    private static bool TopicChanged(DeckSlide previous, DeckSlide slide)
    {
        if (slide.Layout.Contains("Section", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var a = ScenePlanner.Words($"{previous.Title} {previous.KeyMessage}").ToHashSet(StringComparer.Ordinal);
        var b = ScenePlanner.Words($"{slide.Title} {slide.KeyMessage}").ToHashSet(StringComparer.Ordinal);
        if (a.Count == 0 || b.Count == 0)
        {
            return false;
        }

        var shared = a.Intersect(b, StringComparer.Ordinal).Count();
        return (double)shared / a.Union(b, StringComparer.Ordinal).Count() < TopicOverlap;
    }

    private static string Kind(DeckSlide slide, int index) =>
        index == 0 ? "intro" : slide.Layout.Contains("Section", StringComparison.OrdinalIgnoreCase) ? "section" : slide.Elements.Any(element => element.Type == "chart") ? "chart" : "slide";

    private static ScriptLine Line(string display, bool paragraph, string language) => new(display, NarrationSpeech.Spoken(display, language), paragraph);

    private static bool Same(string a, string b) => string.Equals(a.Trim().TrimEnd('.'), b.Trim().TrimEnd('.'), StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\d", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DigitPattern();
}
