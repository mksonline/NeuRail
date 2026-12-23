namespace NeuRail.Infrastructure.Descriptions;

/// <summary>What a look at an object's values found.</summary>
/// <param name="Columns">The columns whose values look sensitive, by the names the source writes.</param>
/// <param name="ValuesSeen">Whether values were looked at at all.</param>
/// <param name="ReadHash">For a whole read at a run, the hash of the column names it gave.</param>
internal sealed record FoundTags(IReadOnlyCollection<string> Columns, bool ValuesSeen, string? ReadHash = null)
{
    /// <summary>Only the structure was read.</summary>
    public static FoundTags None { get; } = new([], ValuesSeen: false);
}
