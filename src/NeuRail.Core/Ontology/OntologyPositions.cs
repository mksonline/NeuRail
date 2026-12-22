namespace NeuRail.Core.Ontology;

/// <summary>Where a part of an ontology document is written: lines and columns from 1, the end just past the part.</summary>
/// <param name="Line">The first line.</param>
/// <param name="Column">The first column.</param>
/// <param name="EndLine">The line the part ends on.</param>
/// <param name="EndColumn">The column just past the part's last character.</param>
public readonly record struct OntologySpan(int Line, int Column, int EndLine, int EndColumn);

/// <summary>
/// Where each part of a document read by <see cref="OntologySerializer"/> was written, by path, so an issue's
/// <see cref="Validation.ValidationIssue.Path"/> finds its line and column. Paths join keys with <c>.</c> and list items
/// with <c>[n]</c>, such as <c>classes.Customer.slots[2]</c> or <c>slots.customer.range</c>.
/// </summary>
public sealed class OntologyPositions
{
    private readonly Dictionary<string, OntologySpan> _values;
    private readonly Dictionary<string, OntologySpan> _keys;

    internal OntologyPositions(Dictionary<string, OntologySpan> values, Dictionary<string, OntologySpan> keys)
    {
        _values = values;
        _keys = keys;
    }

    /// <summary>No positions, for a document built in code.</summary>
    public static OntologyPositions None { get; } = new([], []);

    /// <summary>Where a value is written; failing that, its key; failing that, the nearest enclosing part.</summary>
    /// <param name="path">The path, such as <c>slots.customer.range</c>.</param>
    /// <returns>The span, or <see langword="null"/> when nothing on the path was read.</returns>
    public OntologySpan? Find(string? path)
    {
        while (!string.IsNullOrEmpty(path))
        {
            if (_values.TryGetValue(path, out var span) || _keys.TryGetValue(path, out span))
            {
                return span;
            }

            path = Parent(path);
        }

        return null;
    }

    /// <summary>Where a key is written, such as an unsupported key's name.</summary>
    /// <param name="path">The key's path.</param>
    /// <returns>The span of the key, or of its value or enclosing part when the key wasn't read.</returns>
    public OntologySpan? FindKey(string? path) => path is not null && _keys.TryGetValue(path, out var span) ? span : Find(path);

    /// <summary>The part a line is about, for a click on its number: the first part that starts on it; failing that, the innermost part it is inside.</summary>
    /// <param name="line">The line, from 1.</param>
    /// <returns>The path, such as <c>classes.Customer</c>; <see langword="null"/> when nothing was read there.</returns>
    public string? PathAt(int line)
    {
        // "slots: [a, b]" starts classes.X.slots before its items, so the first column wins. A block's value starts at
        // its first key ("classes" at "Employee:"), so a key wins over a value there.
        var keys = _keys.Where(each => each.Key.Length > 0);
        var spans = _values.Where(each => each.Key.Length > 0);
        return keys.Select(each => (each.Key, each.Value, Order: 0)).Concat(spans.Select(each => (each.Key, each.Value, Order: 1)))
                .Where(each => each.Value.Line == line).OrderBy(each => each.Value.Column).ThenBy(each => each.Order).ThenBy(each => each.Key.Length)
                .Select(each => each.Key).FirstOrDefault()
            ?? spans.Where(each => each.Value.Line < line && line <= each.Value.EndLine).OrderByDescending(each => each.Value.Line).ThenByDescending(each => each.Key.Length)
                .Select(each => each.Key).FirstOrDefault();
    }

    internal static string Parent(string path)
    {
        if (path.EndsWith(']'))
        {
            var open = path.LastIndexOf('[');
            return open > 0 ? path[..open] : string.Empty;
        }

        var dot = path.LastIndexOf('.');
        return dot > 0 ? path[..dot] : string.Empty;
    }
}
