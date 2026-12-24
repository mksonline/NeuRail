using System.Text;

namespace NeuRail.Core.Ontology;

/// <summary>
/// Names as people read them. The far end of a link is called by the link's own name (DEC-124): <c>line_manager</c>
/// reads "Line manager", and it is said only when it isn't just the target's name.
/// </summary>
public static class OntologyNames
{
    /// <summary>A name as words: <c>line_manager</c> and <c>lineManager</c> both read "Line manager".</summary>
    /// <param name="name">The name.</param>
    /// <returns>The words, the first one capitalized.</returns>
    public static string Words(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var words = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] is '_' or ' ')
            {
                if (words.Length > 0 && words[^1] != ' ')
                {
                    words.Append(' ');
                }

                continue;
            }

            if (i > 0 && char.IsUpper(name[i]) && char.IsLower(name[i - 1]))
            {
                words.Append(' ');
            }

            words.Append(words.Length == 0 ? char.ToUpperInvariant(name[i]) : char.ToLowerInvariant(name[i]));
        }

        return words.ToString().TrimEnd();
    }

    /// <summary>Whether two names say the same: case, underscores and spaces don't count.</summary>
    /// <param name="a">A name.</param>
    /// <param name="b">Another name.</param>
    /// <returns><see langword="true"/> when they do.</returns>
    public static bool Same(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return string.Equals(Bare(a), Bare(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The column a detail or link reads: its <c>neurail.column</c>, or the one it is named after.</summary>
    /// <param name="detail">Its name.</param>
    /// <param name="slot">The detail or link.</param>
    /// <returns>The column.</returns>
    public static string ColumnOf(string detail, OntologySlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return slot.Annotation(OntologyAnnotations.Column) ?? detail;
    }

    /// <summary>A name in small letters with underscores: <c>LineManager</c> and <c>Line_Manager</c> become <c>line_manager</c>.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The name in snake case.</returns>
    public static string Snake(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]) && name[i - 1] != '_')
            {
                text.Append('_');
            }

            text.Append(char.ToLowerInvariant(name[i]));
        }

        return text.ToString();
    }

    /// <summary>
    /// The name of a link from a thing to itself: its column's, since the thing's says nothing (<c>MgrID</c> and
    /// <c>mgr_id</c> become <c>mgr</c>).
    /// </summary>
    /// <param name="column">The column the link reads, or its name.</param>
    /// <param name="target">The thing, for a column that is only an id.</param>
    /// <returns>The name.</returns>
    public static string SelfLinkName(string column, string target)
    {
        var name = Snake(column);
        name = (name.EndsWith("_id", StringComparison.Ordinal) ? name[..^3] : name).TrimEnd('_');
        return name.Length == 0 || name == "id" ? Snake(target) : name;
    }

    // A text a user may write is one line: no control characters, nor Unicode's own line and paragraph breaks.
    internal static bool IsOneLine(string text) => !text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');

    private static string Bare(string name) => name.Replace("_", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
}
