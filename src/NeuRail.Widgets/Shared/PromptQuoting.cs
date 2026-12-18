using System.Text.RegularExpressions;

namespace NeuRail.Widgets.Shared;

/// <summary>
/// Quotes untrusted text, such as passages and documents, inside a tag of a prompt, so the model reads it as data:
/// shared by Chat (<c>&lt;source&gt;</c>) and Extract (<c>&lt;document&gt;</c>).
/// </summary>
internal static partial class PromptQuoting
{
    /// <summary>A value for an attribute of the quoting tag: <c>&amp;</c>, <c>"</c> and <c>&lt;</c> escaped.</summary>
    /// <param name="value">The value, such as a file name.</param>
    /// <returns>The escaped value.</returns>
    public static string Attribute(string value) =>
        value.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal);

    /// <summary>The text with every opening or closing <paramref name="tag"/> escaped, so it can't close its own tag and pretend what follows is the user's.</summary>
    /// <param name="text">The untrusted text.</param>
    /// <param name="tag">The tag that quotes it: <c>source</c> or <c>document</c>.</param>
    /// <returns>The text to put inside the tag.</returns>
    public static string Quote(string text, string tag) =>
        AnyTag().Replace(text, match => string.Equals(match.Groups[1].Value, tag, StringComparison.OrdinalIgnoreCase) ? match.Value.Replace("<", "&lt;", StringComparison.Ordinal) : match.Value);

    [GeneratedRegex(@"<\s*/?\s*([A-Za-z]+)\b")]
    private static partial Regex AnyTag();
}
