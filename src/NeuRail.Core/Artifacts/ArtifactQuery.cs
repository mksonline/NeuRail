namespace NeuRail.Core.Artifacts;

/// <summary>Which of its own artifacts a widget lists (<see cref="IArtifactStore.ListAsync"/>); empty members match all.</summary>
public sealed record ArtifactQuery
{
    /// <summary>The most artifacts one list returns.</summary>
    public const int MaxResultsLimit = 1000;

    /// <summary>Only this folder.</summary>
    public ArtifactFolder? Folder { get; init; }

    /// <summary>Only this kind.</summary>
    public string? Kind { get; init; }

    /// <summary>Only this subject.</summary>
    public string? Subject { get; init; }

    /// <summary>The most to return, newest first, from 1 to <see cref="MaxResultsLimit"/>.</summary>
    public int MaxResults { get; init; } = 200;
}
