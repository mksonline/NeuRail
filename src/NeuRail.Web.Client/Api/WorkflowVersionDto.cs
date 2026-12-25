using NeuRail.Core.Model;

namespace NeuRail.Web.Client.Api;

/// <summary>One version of a workflow in its history (R8.5).</summary>
/// <param name="Number">The version's number within its workflow, from 1.</param>
/// <param name="CreatedAt">When it was saved (UTC).</param>
/// <param name="CreatedBy">The user name of who saved it, or <see langword="null"/> when unknown.</param>
public sealed record WorkflowVersionDto(int Number, DateTime CreatedAt, string? CreatedBy)
{
    /// <summary>The number of the version this one restored, or <see langword="null"/> for an ordinary save.</summary>
    public int? RestoredFrom { get; init; }

    /// <summary>Whether the stored workflow has this version's content now.</summary>
    public bool Current { get; init; }
}

/// <summary>A workflow's history, newest first (R8.5).</summary>
/// <param name="Versions">The newest versions, at most <see cref="MaxListed"/>.</param>
/// <param name="Total">How many versions the workflow has.</param>
public sealed record WorkflowHistoryDto(IReadOnlyList<WorkflowVersionDto> Versions, int Total)
{
    /// <summary>The most versions one answer lists.</summary>
    public const int MaxListed = 200;
}

/// <summary>One version with its workflow, to compare or look at (R8.5).</summary>
/// <param name="Version">The version.</param>
/// <param name="Document">The workflow as it was saved.</param>
public sealed record WorkflowVersionDetailDto(WorkflowVersionDto Version, WorkflowDocument Document);

/// <summary>A request to restore a version (R8.5).</summary>
/// <param name="Version">The stored version the editor loaded or last saved, as for a save; a different one answers 409.</param>
public sealed record WorkflowRestoreDto(int Version);
