using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Prompts;

/// <summary>
/// The template syntax of the Prompt Template widget: <c>{name}</c> is a placeholder (letters, digits, <c>_</c> and
/// <c>-</c>), and <c>{{</c> and <c>}}</c> are literal braces. Any other brace is plain text, so JSON in a prompt needs no
/// escaping.
/// </summary>
internal static partial class TemplateText
{
    /// <summary>Lists a template's placeholders.</summary>
    /// <param name="template">The template.</param>
    /// <returns>The placeholder names, each once, in order of first use.</returns>
    public static IEnumerable<string> Placeholders(string template) =>
        Token().Matches(template).Where(match => match.Groups[1].Success).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal);

    /// <summary>Fills a template's placeholders and unescapes its doubled braces.</summary>
    /// <param name="template">The template.</param>
    /// <param name="values">The values by placeholder name.</param>
    /// <returns>The filled text; a placeholder without a value stays as it is.</returns>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values) =>
        Token().Replace(template, match => match.Value switch
        {
            "{{" => "{",
            "}}" => "}",
            _ => values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value,
        });

    [GeneratedRegex(@"\{\{|\}\}|\{([A-Za-z0-9_-]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
