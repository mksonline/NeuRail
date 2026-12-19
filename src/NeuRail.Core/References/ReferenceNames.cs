namespace NeuRail.Core.References;

/// <summary>
/// The rule for the names that references point to, variables (<c>$var:</c>) and API keys (<c>$api:</c>): C# naming
/// conventions as the owner chose them (Q18, Q19): an ASCII letter or <c>_</c>, then ASCII letters, digits or
/// <c>_</c>, at most <see cref="MaxLength"/> characters. Names are unique in a workspace whatever their case, so
/// <c>Audience</c> and <c>audience</c> are the same variable.
/// </summary>
/// <remarks>C# keywords are allowed: the reference's sign already marks a name (DEC-041).</remarks>
public static class ReferenceNames
{
    /// <summary>The longest name.</summary>
    public const int MaxLength = 64;

    /// <summary>How names compare: ignoring case, as the workspace's unique indexes do.</summary>
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>What a valid name looks like, for messages and helper texts.</summary>
    public const string Rule = "Start with a letter or _, then use letters, digits or _ (at most 64 characters).";

    /// <summary>Whether a text is a valid name.</summary>
    /// <param name="name">The text to check.</param>
    /// <returns><see langword="true"/> when the name follows the rule.</returns>
    public static bool IsValid(string? name) =>
        name is { Length: > 0 and <= MaxLength } && IsStart(name[0]) && name.AsSpan(1).IndexOfAnyExcept(NameChars) < 0;

    /// <summary>Whether a character may start a name.</summary>
    /// <param name="c">The character.</param>
    /// <returns><see langword="true"/> for an ASCII letter or <c>_</c>.</returns>
    public static bool IsStart(char c) => char.IsAsciiLetter(c) || c == '_';

    /// <summary>Whether a character may follow the first one in a name.</summary>
    /// <param name="c">The character.</param>
    /// <returns><see langword="true"/> for an ASCII letter, digit or <c>_</c>.</returns>
    public static bool IsPart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private static readonly System.Buffers.SearchValues<char> NameChars =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");
}
