using NeuRail.Infrastructure.Data;

namespace NeuRail.Infrastructure.Descriptions;

/// <summary>What changed in an object's structure since it was described.</summary>
/// <param name="Added">The columns that are new.</param>
/// <param name="Removed">The columns that went away.</param>
/// <param name="Changed">The columns with another type, key or rule.</param>
public sealed record SourceChange(IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Changed)
{
    /// <summary>Compares two lists of columns.</summary>
    /// <param name="before">The columns described earlier.</param>
    /// <param name="after">The columns now.</param>
    /// <returns>The change.</returns>
    internal static SourceChange Between(IReadOnlyList<DescribedColumn> before, IReadOnlyList<DescribedColumn> after)
    {
        var old = before.GroupBy(column => column.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var now = after.Select(column => column.Name).ToHashSet(StringComparer.Ordinal);
        return new(
            [.. after.Where(column => !old.ContainsKey(column.Name)).Select(column => column.Name)],
            [.. old.Keys.Where(name => !now.Contains(name))],
            [.. after.Where(column => old.TryGetValue(column.Name, out var was) && was != column).Select(column => column.Name)]);
    }
}

/// <summary>A description as it is after it was saved.</summary>
/// <param name="Row">The stored description.</param>
/// <param name="Change">What changed, when it was made again; <see langword="null"/> when it is new or the same.</param>
internal sealed record SavedDescription(SourceDescription Row, SourceChange? Change);
