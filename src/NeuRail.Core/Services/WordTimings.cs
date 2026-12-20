namespace NeuRail.Core.Services;

/// <summary>
/// Estimates when each word of a text is said inside a clip of known length (M13.2 plan §12 D3): engines such as Flite
/// and the OpenAI speech API give no word timings, so each word gets a share of the clip weighted by its syllables, with
/// a pause after commas and sentence ends. Used for HIGHLIGHT marks and captions; FCH8305 tells the user.
/// </summary>
public static class WordTimings
{
    /// <summary>The weight of the pause after a comma, semicolon or colon, in syllables.</summary>
    public const double CommaPause = 1;

    /// <summary>The weight of the pause after a sentence's end, in syllables.</summary>
    public const double SentencePause = 2;

    /// <summary>Estimates the timings of every word in a text said over a duration.</summary>
    /// <param name="text">The text as sent to the engine.</param>
    /// <param name="duration">The clip's measured length.</param>
    /// <returns>One timing per word, in order, monotonic and inside the duration.</returns>
    public static IReadOnlyList<WordTiming> Estimate(string text, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = Words(text);
        if (words.Count == 0 || duration <= TimeSpan.Zero)
        {
            return [];
        }

        var weights = words.Select(word => (Say: (double)Syllables(text.AsSpan(word.From, word.To - word.From)), Pause: PauseAfter(text, word.To))).ToList();
        var total = weights.Sum(weight => weight.Say + weight.Pause);
        var tick = duration.Ticks / total;
        var timings = new List<WordTiming>(words.Count);
        double at = 0;
        for (var index = 0; index < words.Count; index++)
        {
            var length = weights[index].Say * tick;
            timings.Add(new WordTiming(TimeSpan.FromTicks((long)at), TimeSpan.FromTicks((long)length), words[index].From, words[index].To));
            at += length + (weights[index].Pause * tick);
        }

        return timings;
    }

    /// <summary>The words of a text: runs of letters, digits and inner punctuation, with their character ranges.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Each word's first character and the character after its last.</returns>
    public static IReadOnlyList<(int From, int To)> Words(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = new List<(int From, int To)>();
        var index = 0;
        while (index < text.Length)
        {
            while (index < text.Length && !char.IsLetterOrDigit(text[index]))
            {
                index++;
            }

            var from = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            var to = index;
            while (to > from && !char.IsLetterOrDigit(text[to - 1]))
            {
                to--;
            }

            if (to > from)
            {
                words.Add((from, to));
            }
        }

        return words;
    }

    /// <summary>Counts a word's syllables roughly: groups of vowels, at least one; digits count one per digit.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The count.</returns>
    public static int Syllables(ReadOnlySpan<char> word)
    {
        var count = 0;
        var inVowel = false;
        foreach (var letter in word)
        {
            if (char.IsDigit(letter))
            {
                count++;
                inVowel = false;
                continue;
            }

            var vowel = "aeiouyAEIOUY".Contains(letter, StringComparison.Ordinal);
            if (vowel && !inVowel)
            {
                count++;
            }

            inVowel = vowel;
        }

        // A silent final e ("note") doesn't count when the word has another vowel group.
        if (count > 1 && word.Length > 2 && (word[^1] is 'e' or 'E') && !"aeiouyAEIOUY".Contains(word[^2], StringComparison.Ordinal))
        {
            count--;
        }

        return Math.Max(1, count);
    }

    private static double PauseAfter(string text, int to)
    {
        for (var index = to; index < text.Length && !char.IsWhiteSpace(text[index]); index++)
        {
            switch (text[index])
            {
                case '.' or '!' or '?':
                    return SentencePause;
                case ',' or ';' or ':' or '–' or '—':
                    return CommaPause;
            }
        }

        return 0;
    }
}
