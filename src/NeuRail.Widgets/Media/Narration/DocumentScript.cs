using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>A run of sentences from one block: said together, a paragraph when <see cref="Paragraph"/> is set.</summary>
/// <param name="Sentences">The written sentences.</param>
/// <param name="Paragraph">Whether it starts a paragraph.</param>
/// <param name="Kind">The block it came from.</param>
internal sealed record ScriptUnit(IReadOnlyList<string> Sentences, bool Paragraph, BlockKind Kind);

/// <summary>
/// A document's script by rules (M13.3 plan §4): As written keeps the cleaned sentences, Narrated rewrites them for the
/// ear (parentheses, long sentences, defined abbreviations), Summary keeps the best sentences within a word budget in the
/// document's order. Tables, figures, code and formulas are said as short descriptions in every mode.
/// </summary>
internal static partial class DocumentScript
{
    /// <summary>The most words a summary without a target keeps (about 15 minutes).</summary>
    public const int MaxDefaultSummaryWords = 2250;

    /// <summary>The units of a chapter: its blocks as sentences, descriptions for tables, figures and code.</summary>
    /// <param name="chapter">The chapter.</param>
    /// <param name="described">Counts the descriptions made (FCH8405).</param>
    /// <returns>The units, in order.</returns>
    public static List<ScriptUnit> Units(DocChapter chapter, ref int described)
    {
        var units = new List<ScriptUnit>();
        var previous = (BlockKind?)null;
        foreach (var block in chapter.Blocks)
        {
            switch (block.Kind)
            {
                case BlockKind.Heading:
                    units.Add(new ScriptUnit([NarrationSpeech.Sentence(block.Text)], true, BlockKind.Heading));
                    break;
                case BlockKind.Paragraph:
                    units.Add(new ScriptUnit(NarrationSpeech.Sentences(block.Text), true, BlockKind.Paragraph));
                    break;
                case BlockKind.ListItem:
                    units.Add(new ScriptUnit([NarrationSpeech.Sentence(NarrationSpeech.Capitalize(block.Text))], previous != BlockKind.ListItem, BlockKind.ListItem));
                    break;
                case BlockKind.Table:
                    units.Add(new ScriptUnit(TableSpeech.Describe(block.Rows, block.Text.Length == 0 ? null : block.Text), true, BlockKind.Table));
                    described++;
                    break;
                case BlockKind.Figure:
                    units.Add(new ScriptUnit([Figure(block.Text)], true, BlockKind.Figure));
                    described++;
                    break;
                case BlockKind.Code:
                    var lines = block.Text.Split('\n').Count(line => line.Trim().Length > 0);
                    units.Add(new ScriptUnit([$"Here the document shows {(block.Language is { } language ? $"a {language}" : "a")} code example of {lines} {(lines == 1 ? "line" : "lines")}."], true, BlockKind.Code));
                    described++;
                    break;
                case BlockKind.Formula:
                    units.Add(new ScriptUnit(["Here the document shows a formula."], true, BlockKind.Formula));
                    described++;
                    break;
            }

            previous = block.Kind;
        }

        return [.. units.Where(unit => unit.Sentences.Count > 0)];
    }

    /// <summary>A chapter's lines in As written or Narrated mode.</summary>
    /// <param name="units">The chapter's units.</param>
    /// <param name="mode">As written or Narrated.</param>
    /// <param name="language">The language for the spoken form.</param>
    /// <returns>The lines.</returns>
    public static List<ScriptLine> Lines(IReadOnlyList<ScriptUnit> units, NarrationMode mode, string language)
    {
        var lines = new List<ScriptLine>();
        foreach (var unit in units)
        {
            var sentences = mode == NarrationMode.Narrated && unit.Kind is BlockKind.Paragraph or BlockKind.ListItem
                ? unit.Sentences.SelectMany(NarrationSpeech.Narrated).ToList()
                : [.. unit.Sentences];
            AddLines(lines, sentences, unit.Paragraph, language);
        }

        return lines;
    }

    /// <summary>Adds a paragraph's sentences as lines of at most 1,000 characters.</summary>
    /// <param name="lines">Receives the lines.</param>
    /// <param name="sentences">The sentences.</param>
    /// <param name="paragraph">Whether the first line starts a paragraph.</param>
    /// <param name="language">The language.</param>
    public static void AddLines(List<ScriptLine> lines, IReadOnlyList<string> sentences, bool paragraph, string language)
    {
        var first = true;
        foreach (var line in NarrationSpeech.Lines(sentences))
        {
            lines.Add(new ScriptLine(line, NarrationSpeech.Spoken(line, language), first && paragraph));
            first = false;
        }
    }

    /// <summary>The word budget of a summary: the target's words, or a fifth of the text (at most 15 minutes).</summary>
    /// <param name="targetMinutes">The target, or null.</param>
    /// <param name="totalWords">The words of the whole text.</param>
    /// <returns>The budget in words.</returns>
    public static int Budget(double? targetMinutes, int totalWords) =>
        targetMinutes is > 0 ? (int)Math.Round(targetMinutes.Value * Shared.SpeechPace.WordsPerMinute) : Math.Clamp(totalWords / 5, 1, MaxDefaultSummaryWords);

    /// <summary>
    /// The extractive summary (M13.3 plan §4): sentences scored by place (first in a chapter or a paragraph), numbers,
    /// conclusion cues and conclusion chapters; every chapter's first sentence while the budget allows, then the best
    /// others; the document's order kept.
    /// </summary>
    /// <param name="chapters">Each chapter's title and units.</param>
    /// <param name="budget">The most words.</param>
    /// <returns>Each chapter's kept units, in order (a chapter may keep none).</returns>
    public static List<List<ScriptUnit>> Summarize(IReadOnlyList<(string Title, IReadOnlyList<ScriptUnit> Units)> chapters, int budget)
    {
        var candidates = new List<(int Chapter, int Unit, int Sentence, double Score, int Words, bool First)>();
        for (var c = 0; c < chapters.Count; c++)
        {
            var weight = ConclusionPattern().IsMatch(chapters[c].Title) ? 1.5 : 1;
            var firstInChapter = true;
            for (var u = 0; u < chapters[c].Units.Count; u++)
            {
                var unit = chapters[c].Units[u];
                if (unit.Kind == BlockKind.Heading)
                {
                    continue;
                }

                for (var s = 0; s < unit.Sentences.Count; s++)
                {
                    var sentence = unit.Sentences[s];
                    var words = NarrationSpeech.WordCount(sentence);
                    var score = (firstInChapter ? 3 : 0) + (s == 0 ? 1 : 0) + (DigitPattern().IsMatch(sentence) ? 1.5 : 0) + (CuePattern().IsMatch(sentence) ? 2 : 0)
                        + (unit.Kind is BlockKind.Table or BlockKind.Figure ? 0.5 : 0) + (words < 5 ? -2 : words > 40 ? -1 : 0);
                    candidates.Add((c, u, s, score * weight, words, firstInChapter));
                    firstInChapter = false;
                }
            }
        }

        var kept = new HashSet<(int, int, int)>();
        var used = 0;
        foreach (var candidate in candidates.Where(candidate => candidate.First).OrderByDescending(candidate => candidate.Score).ThenBy(candidate => candidate.Chapter))
        {
            if (used + candidate.Words <= budget || kept.Count == 0)
            {
                kept.Add((candidate.Chapter, candidate.Unit, candidate.Sentence));
                used += candidate.Words;
            }
        }

        foreach (var candidate in candidates.Where(candidate => !candidate.First).OrderByDescending(candidate => candidate.Score).ThenBy(candidate => candidate.Chapter).ThenBy(candidate => candidate.Unit).ThenBy(candidate => candidate.Sentence))
        {
            if (used + candidate.Words <= budget)
            {
                kept.Add((candidate.Chapter, candidate.Unit, candidate.Sentence));
                used += candidate.Words;
            }
        }

        var result = new List<List<ScriptUnit>>(chapters.Count);
        for (var c = 0; c < chapters.Count; c++)
        {
            var units = new List<ScriptUnit>();
            for (var u = 0; u < chapters[c].Units.Count; u++)
            {
                var unit = chapters[c].Units[u];
                var sentences = unit.Sentences.Where((_, s) => kept.Contains((c, u, s))).ToList();
                if (sentences.Count > 0)
                {
                    units.Add(unit with { Sentences = sentences, Paragraph = true });
                }
            }

            result.Add(units);
        }

        return result;
    }

    // "Figure 3: Revenue by quarter" → "Figure 3 shows revenue by quarter."; a picture's description → "A picture shows …".
    private static string Figure(string caption)
    {
        if (FigureCaptionPattern().Match(caption) is { Success: true } match)
        {
            return NarrationSpeech.Sentence($"{match.Groups["name"].Value} shows {Lower(match.Groups["caption"].Value.Trim().TrimEnd('.'))}");
        }

        return NarrationSpeech.Sentence($"A picture shows {Lower(caption.Trim().TrimEnd('.'))}");
    }

    private static string Lower(string text) => text.Length > 1 && char.IsUpper(text[0]) && !char.IsUpper(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    [GeneratedRegex(@"^(?<name>(?:Figure|Fig\.|Chart|Graph|Diagram|Exhibit|Illustration)\s+\d{1,3})[.:]?\s+(?<caption>.+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex FigureCaptionPattern();

    [GeneratedRegex(@"conclu|summary|recommend|next steps|findings|outcome|takeaway|key points", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex ConclusionPattern();

    [GeneratedRegex(@"\b(in conclusion|overall|in summary|we recommend|recommend|therefore|as a result|key|result|found|shows|increase|decrease|grew|fell|must|should|important)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex CuePattern();

    [GeneratedRegex(@"\d", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DigitPattern();
}
