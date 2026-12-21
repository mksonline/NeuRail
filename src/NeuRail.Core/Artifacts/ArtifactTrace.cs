namespace NeuRail.Core.Artifacts;

/// <summary>
/// The trace detail keys that carry the artifacts a step touched (spec §10, DEC-093): each holds one value per line
/// (artifact display ids, or for <see cref="Override"/> the corrections). The engine raises them after each step; no new
/// run event is needed.
/// </summary>
public static class ArtifactTrace
{
    /// <summary>The prefix of every artifact detail key.</summary>
    public const string Prefix = "artifact:";

    /// <summary>Artifacts the step opened without looking them up by key.</summary>
    public const string Read = Prefix + "read";

    /// <summary>Artifacts the step found by key instead of doing the work again, or that came with the cached step.</summary>
    public const string Reused = Prefix + "reused";

    /// <summary>Artifacts the step made.</summary>
    public const string Produced = Prefix + "produced";

    /// <summary>The user's corrections the step applied, as <c>kind/subject → value</c>.</summary>
    public const string Override = Prefix + "override";

    /// <summary>The most values one detail lists; the message keeps the full counts.</summary>
    public const int MaxIdsPerRole = 50;

    /// <summary>The values of a detail, one per line.</summary>
    /// <param name="detail">The detail's value.</param>
    /// <returns>The values.</returns>
    public static IReadOnlyList<string> Lines(string? detail) =>
        string.IsNullOrEmpty(detail) ? [] : detail.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
