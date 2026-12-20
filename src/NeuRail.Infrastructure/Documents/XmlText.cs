namespace NeuRail.Infrastructure.Documents;

/// <summary>Text made safe for an Office file's XML: characters XML 1.0 can't hold are left out.</summary>
internal static class XmlText
{
    /// <summary>The text without characters XML 1.0 can't hold, so a stray control character can't make a file unreadable.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text, or a copy without the characters.</returns>
    public static string Safe(string text) => text.All(IsValid) ? text : new string([.. text.Where(IsValid)]);

    /// <summary>Whether XML 1.0 can hold the character (surrogate pairs pass; a lone surrogate is kept, as the SDK escapes it).</summary>
    /// <param name="c">The character.</param>
    /// <returns><see langword="true"/> when it can.</returns>
    public static bool IsValid(char c) => c is '\t' or '\n' or '\r' || (c >= ' ' && c != '￾' && c != '￿');
}
