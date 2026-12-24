namespace NeuRail.Infrastructure.Descriptions;

/// <summary>
/// What changed about a source since a person last saved or accepted its edits (R6.9). It only informs: the edits hold whatever
/// changed, and the person decides whether they still fit.
/// </summary>
/// <param name="Moved">Whether the source is on another server, in another database or in another folder.</param>
/// <param name="Marks">The edited columns that are another kind now, or gone.</param>
public sealed record SourceReview(bool Moved, IReadOnlyList<ColumnMark> Marks)
{
    /// <summary>Whether there is something to look at.</summary>
    public bool IsDue => Moved || Marks.Count > 0;

    /// <summary>Compares a table or file with what it was when its edits were saved; with no edits left there is nothing to look at.</summary>
    /// <param name="now">Its structure now.</param>
    /// <param name="edits">Its edits.</param>
    /// <param name="place">Where the source is now (<see cref="SourcePlace"/>).</param>
    /// <returns>What changed.</returns>
    internal static SourceReview Of(SourceStructure now, SourceEdits edits, string place)
    {
        var kinds = KindsOf(now);
        return new SourceReview(
            !edits.IsEmpty && edits.Place is { } was && was != place,
            [.. edits.Columns.Where(column => kinds.TryGetValue(column.Key, out var kind) ? kind != column.Value.Kind : column.Value.IsGone is not true)
                .OrderBy(column => column.Key, StringComparer.Ordinal)
                .Select(column => new ColumnMark(column.Key, !kinds.ContainsKey(column.Key), column.Value.Kind, kinds.GetValueOrDefault(column.Key)))]);
    }

    /// <summary>The kind of each column, by its name; of two with one name, the first.</summary>
    /// <param name="structure">The structure.</param>
    /// <returns>The kinds; <see langword="null"/> for text.</returns>
    internal static Dictionary<string, string?> KindsOf(SourceStructure structure)
    {
        var kinds = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var column in structure.Columns)
        {
            kinds.TryAdd(column.Name, column.Range);
        }

        return kinds;
    }
}

/// <summary>An edited column that isn't what it was.</summary>
/// <param name="Column">The column.</param>
/// <param name="IsGone">Whether the source no longer has it.</param>
/// <param name="Was">Its kind when the edits were saved; <see langword="null"/> for text.</param>
/// <param name="Now">Its kind now; <see langword="null"/> for text, or when it is gone.</param>
public sealed record ColumnMark(string Column, bool IsGone, string? Was, string? Now)
{
    /// <summary>Its kind when the edits were saved, in words.</summary>
    public string WasWords => SourceStructure.KindName(Was);

    /// <summary>Its kind now, in words.</summary>
    public string NowWords => IsGone ? "gone" : SourceStructure.KindName(Now);
}
