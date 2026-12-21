using System.Text;
using System.Text.RegularExpressions;
using NeuRail.Widgets.Media.Shared;

namespace NeuRail.Widgets.Media.Narration;

/// <summary>
/// Narration's text rules (M13.3 plan §4): sentences, the spoken form (M13.1's <see cref="SpokenText"/>, plus initialisms
/// spelled letter by letter for the voice) and the Narrated rewrite by rules (parentheses, long sentences, defined
/// abbreviations). The written form is never changed for the transcript except by the Narrated rewrite.
/// </summary>
internal static partial class NarrationSpeech
{
    /// <summary>A sentence longer than this many words is split when it can be (spec: "under about 25 words").</summary>
    public const int LongSentence = 25;

    /// <summary>The longest line said in one voice clip, in characters.</summary>
    public const int MaxLine = 1000;

    // Acronyms people say as words; anything else of 2–6 capitals is spelled.
    private static readonly HashSet<string> SaidAsWords = new(StringComparer.Ordinal)
    {
        "NATO", "NASA", "UNESCO", "UNICEF", "OPEC", "FIFA", "ASAP", "COVID", "LIDAR", "RADAR", "LASER", "SCUBA", "AIDS",
        "PIN", "RAM", "ROM", "SIM", "GIF", "JPEG", "WAN", "SaaS", "OK", "IKEA", "ESG", "API", "APIs",
    };

    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "dr", "prof", "st", "vs", "etc", "e.g", "i.e", "no", "fig", "approx", "inc", "ltd", "co", "jr", "sr", "dept", "est", "vol", "p", "pp",
    };

    /// <summary>Splits a text into sentences, keeping abbreviations such as e.g. and Dr. inside them.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The sentences, trimmed.</returns>
    public static List<string> Sentences(string text)
    {
        var sentences = new List<string>();
        var start = 0;
        foreach (Match match in BreakPattern().Matches(text))
        {
            var before = text[start..match.Index].TrimEnd();
            var lastWord = LastWordPattern().Match(before) is { Success: true } word ? word.Groups["w"].Value.TrimEnd('.') : string.Empty;
            if (Abbreviations.Contains(lastWord) || (lastWord.Length == 1 && char.IsUpper(lastWord[0])))
            {
                continue;
            }

            sentences.Add(before.Trim());
            start = match.Index + match.Length;
        }

        if (start < text.Length)
        {
            sentences.Add(text[start..].Trim());
        }

        return [.. sentences.Where(sentence => sentence.Length > 0)];
    }

    /// <summary>The spoken form of a written text: numbers and units (English), then initialisms letter by letter.</summary>
    /// <param name="display">The written text.</param>
    /// <param name="language">The language.</param>
    /// <returns>What the voice says.</returns>
    public static string Spoken(string display, string? language)
    {
        var text = SpokenText.Of(display, language);
        if (!SpokenText.Speaks(language))
        {
            return text;
        }

        var letters = text.Count(char.IsLetter);
        if (letters > 0 && text.Count(char.IsUpper) * 2 > letters)
        {
            return text; // a line in capitals: spelling every word would be worse
        }

        return InitialismPattern().Replace(text, match =>
        {
            var word = match.Value;
            var core = word.EndsWith('s') ? word[..^1] : word;
            if (SaidAsWords.Contains(word) || SaidAsWords.Contains(core) || RomanPattern().IsMatch(word))
            {
                return word;
            }

            var spelled = string.Join(' ', core.Select(character => character.ToString()));
            return word.EndsWith('s') ? spelled + "s" : spelled;
        });
    }

    /// <summary>
    /// The Narrated rewrite by rules: a defined abbreviation's parentheses become "Long Name, or ABC,"; short parentheses
    /// become commas and long ones a sentence of their own; sentences over 25 words split at a semicolon or at ", and",
    /// ", but", ", so", ", while", ", because", ", although" or ", whereas" when both halves have 6 words or more.
    /// </summary>
    /// <param name="sentence">One written sentence.</param>
    /// <returns>The sentences to say instead, every fact kept.</returns>
    public static List<string> Narrated(string sentence)
    {
        var text = DefinedPattern().Replace(sentence, match => $"{match.Groups["long"].Value}, or {match.Groups["abbr"].Value},");
        var extra = new List<string>();
        text = ParenthesesPattern().Replace(text, match =>
        {
            var inner = match.Groups["inner"].Value.Trim();
            if (WordCount(inner) <= 8)
            {
                return ", " + inner + ",";
            }

            extra.Add(Capitalize(inner.TrimEnd('.')) + ".");
            return string.Empty;
        });
        text = Tidy(text);
        var result = new List<string>();
        foreach (var part in Split(text))
        {
            result.Add(part);
        }

        result.AddRange(extra);
        return result;
    }

    /// <summary>Cuts a paragraph into lines of at most <see cref="MaxLine"/> characters at sentence ends.</summary>
    /// <param name="sentences">The paragraph's sentences.</param>
    /// <returns>The lines.</returns>
    public static List<string> Lines(IEnumerable<string> sentences)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var raw in sentences)
        {
            var sentence = raw.Length > MaxLine ? raw[..MaxLine] : raw;
            if (current.Length > 0 && current.Length + 1 + sentence.Length > MaxLine)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(sentence);
        }

        if (current.Length > 0)
        {
            lines.Add(current.ToString());
        }

        return lines;
    }

    /// <summary>The number of words in a text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The count.</returns>
    public static int WordCount(string text) => Core.Services.WordTimings.Words(text).Count;

    /// <summary>The text with its first letter in upper case.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text.</returns>
    public static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>A sentence that ends in punctuation: a period is added when it has none.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The sentence.</returns>
    public static string Sentence(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return trimmed;
        }

        if (trimmed[^1] is ':' or ';' or ',')
        {
            trimmed = trimmed[..^1].TrimEnd() + ".";
        }

        return ".!?…\"”".Contains(trimmed[^1], StringComparison.Ordinal) ? trimmed : trimmed + ".";
    }

    // Splits a long sentence where both halves are long enough, until every part is short or can't be split.
    private static IEnumerable<string> Split(string sentence)
    {
        if (WordCount(sentence) <= LongSentence)
        {
            yield return sentence;
            yield break;
        }

        foreach (var cut in new[] { "; ", ", and ", ", but ", ", so ", ", while ", ", because ", ", although ", ", whereas " })
        {
            var index = Middle(sentence, cut);
            if (index > 0)
            {
                var first = Sentence(sentence[..index].Trim());
                var rest = sentence[(index + cut.Length)..].Trim();
                if (cut != "; ")
                {
                    rest = cut.Trim(' ', ',') + " " + rest;
                }

                foreach (var part in Split(first))
                {
                    yield return part;
                }

                foreach (var part in Split(Capitalize(rest)))
                {
                    yield return part;
                }

                yield break;
            }
        }

        yield return sentence;
    }

    // The occurrence of a cut nearest the middle that leaves 6 words or more on each side, or -1.
    private static int Middle(string sentence, string cut)
    {
        var best = -1;
        var middle = sentence.Length / 2;
        for (var index = sentence.IndexOf(cut, StringComparison.Ordinal); index >= 0; index = sentence.IndexOf(cut, index + 1, StringComparison.Ordinal))
        {
            if (WordCount(sentence[..index]) >= 6 && WordCount(sentence[(index + cut.Length)..]) >= 6 && (best < 0 || Math.Abs(index - middle) < Math.Abs(best - middle)))
            {
                best = index;
            }
        }

        return best;
    }

    private static string Tidy(string text)
    {
        text = SpacesPattern().Replace(text, " ");
        text = text.Replace(" ,", ",", StringComparison.Ordinal).Replace(",,", ",", StringComparison.Ordinal).Replace(",.", ".", StringComparison.Ordinal)
            .Replace(", .", ".", StringComparison.Ordinal).Replace(",;", ";", StringComparison.Ordinal).Replace(" .", ".", StringComparison.Ordinal);
        return text.Trim();
    }

    [GeneratedRegex(@"(?<=[.!?…])[""”’)]?\s+(?=[\p{Lu}\d""“'(])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex BreakPattern();

    [GeneratedRegex(@"(?<w>[\p{L}.]+)\.?[""”’)]?$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex LastWordPattern();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])[A-Z][A-Za-z]?[A-Z]{0,4}[A-Z]s?(?![\p{L}\p{N}])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex InitialismPattern();

    [GeneratedRegex(@"^(?=[MDCLXVI]+$)M{0,3}(CM|CD|D?C{0,3})(XC|XL|L?X{0,3})(IX|IV|V?I{0,3})$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RomanPattern();

    [GeneratedRegex(@"(?<long>\p{Lu}[\p{L}\-]*(?:\s+(?:of|and|for|the|&|\p{Lu}[\p{L}\-]*)){1,7})\s*\((?<abbr>[A-Z][A-Za-z]{1,7})\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DefinedPattern();

    [GeneratedRegex(@"\s*\((?<inner>[^()]{1,300})\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ParenthesesPattern();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SpacesPattern();
}
