using System.Text;
using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Quotes untrusted text, such as passages and documents, inside a tag of a prompt, so the model reads it as data:
/// shared by Chat (<c>&lt;source&gt;</c>), Extract and the document introspector (<c>&lt;document&gt;</c>), which links this file.
/// </summary>
internal static partial class PromptQuoting
{
    /// <summary>A value for an attribute of the quoting tag: <c>&amp;</c>, <c>"</c> and <c>&lt;</c> escaped.</summary>
    /// <param name="value">The value, such as a file name.</param>
    /// <returns>The escaped value.</returns>
    public static string Attribute(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal);

    /// <summary>
    /// The text with every opening or closing <paramref name="tag"/> escaped, so it can't close its own tag and pretend
    /// what follows is the user's. Look-alikes count too: the full-width and small <c>&lt;</c> and <c>/</c> (U+FF1C,
    /// U+FE64, U+FF0F) and full-width letters, which a model may read as the plain ones.
    /// </summary>
    /// <param name="text">The untrusted text.</param>
    /// <param name="tag">The tag that quotes it: <c>source</c> or <c>document</c>.</param>
    /// <returns>The text to put inside the tag.</returns>
    public static string Quote(string text, string tag) =>
        AnyTag().Replace(text, match => string.Equals(match.Groups[1].Value.Normalize(NormalizationForm.FormKC), tag, StringComparison.OrdinalIgnoreCase)
            ? "&lt;" + match.Value[1..]
            : match.Value);

    [GeneratedRegex(@"[<\uFF1C\uFE64]\s*[/\uFF0F]?\s*([A-Za-z\uFF21-\uFF3A\uFF41-\uFF5A]+)")]
    private static partial Regex AnyTag();
}
