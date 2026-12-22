using NeuRail.Core.Descriptors;

namespace NeuRail.Web.Client.Editor;

/// <summary>
/// The widget search of the panel and of the link-drop picker (R4.19, AR-F6). Every typed word must match the widget:
/// the start of a word in its name, keywords, category or description, or any part of its name. Results rank by where
/// the words matched, name first, then keyword, then category, then description; equal ranks go by name.
/// </summary>
public static class WidgetSearch
{
    private const int NoMatch = int.MaxValue;
    private static readonly char[] Separators = [' ', '\t', ',', ';'];

    /// <summary>Finds and ranks the widgets that match a query.</summary>
    /// <param name="widgets">The widgets to search.</param>
    /// <param name="query">What was typed; empty or blank keeps every widget, by name.</param>
    /// <returns>The matches, best first.</returns>
    public static IReadOnlyList<WidgetDescriptor> Find(IEnumerable<WidgetDescriptor> widgets, string? query)
    {
        ArgumentNullException.ThrowIfNull(widgets);
        var words = (query ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return
        [
            .. widgets
                .Select(widget => (widget, rank: Rank(widget, words)))
                .Where(item => item.rank != NoMatch)
                .OrderBy(item => item.rank)
                .ThenBy(item => item.widget.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => item.widget),
        ];
    }

    /// <summary>How well a widget matches the typed words: lower is better.</summary>
    /// <param name="widget">The widget.</param>
    /// <param name="words">The typed words.</param>
    /// <returns>The sum of each word's best place, or <see cref="int.MaxValue"/> when a word matches nowhere.</returns>
    public static int Rank(WidgetDescriptor widget, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(widget);
        ArgumentNullException.ThrowIfNull(words);
        var total = 0;
        foreach (var word in words)
        {
            var place = Place(widget, word);
            if (place == NoMatch)
            {
                return NoMatch;
            }

            total += place;
        }

        return total;
    }

    // Where one word matches best: 0 a word of the name starts with it, 1 the name holds it, 2 a keyword, 3 the
    // category, 4 a word of the description.
    private static int Place(WidgetDescriptor widget, string word) =>
        StartsAWord(widget.Name, word) ? 0
        : widget.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ? 1
        : widget.Keywords.Any(keyword => StartsAWord(keyword, word)) ? 2
        : StartsAWord(widget.Category, word) ? 3
        : StartsAWord(widget.Description, word) ? 4
        : NoMatch;

    private static bool StartsAWord(string? text, string word)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1]))
            {
                return true;
            }
        }

        return false;
    }
}
