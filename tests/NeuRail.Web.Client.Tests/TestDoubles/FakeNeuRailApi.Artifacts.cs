using NeuRail.Web.Client.Api;

namespace NeuRail.Web.Client.Tests.TestDoubles;

/// <summary>Artifacts and decisions (DEC-093): scripted answers and the requests sent.</summary>
public sealed partial class FakeNeuRailApi
{
    /// <summary>The artifacts every listing answers with, filtered by widget and run like the server.</summary>
    public List<ArtifactDto> Artifacts { get; } = [];

    /// <summary>The runs a listing answers with.</summary>
    public List<ArtifactRunDto> ArtifactRuns { get; } = [];

    /// <summary>The detail each artifact id answers with; one with no versions and no uses otherwise.</summary>
    public Dictionary<string, ArtifactDetailDto> ArtifactDetails { get; } = [];

    /// <summary>The preview each artifact id answers with; a "not found" problem otherwise.</summary>
    public Dictionary<string, ArtifactContentDto> ArtifactContents { get; } = [];

    /// <summary>The decisions the Decisions tab reads.</summary>
    public List<WidgetDecisionsDto> Decisions { get; } = [];

    /// <inheritdoc />
    public Task<ArtifactListDto> GetArtifactsAsync(Guid projectId, string workflowId, string? widgetId, string? runId, CancellationToken cancellationToken)
    {
        Record($"GetArtifacts {projectId}|{workflowId}|{widgetId}|{runId}", cancellationToken);
        var items = Artifacts
            .Where(item => widgetId is null || item.WidgetId == widgetId)
            .Where(item => runId is null || item.LastRunId == runId)
            .ToList();
        var counts = Artifacts.GroupBy(item => item.WidgetId).ToDictionary(group => group.Key, group => group.Count());
        return Task.FromResult(new ArtifactListDto(items, ArtifactRuns, counts));
    }

    /// <inheritdoc />
    public Task<ArtifactDetailDto?> GetArtifactAsync(Guid projectId, string artifactId, CancellationToken cancellationToken)
    {
        Record($"GetArtifact {projectId}|{artifactId}", cancellationToken);
        var found = ArtifactDetails.GetValueOrDefault(artifactId)
            ?? (Artifacts.FirstOrDefault(item => item.Id == artifactId) is { } item ? new ArtifactDetailDto(item, item.WidgetId, [], []) : null);
        return Task.FromResult(found);
    }

    /// <inheritdoc />
    public Task<ArtifactContentDto> GetArtifactContentAsync(Guid projectId, string artifactId, CancellationToken cancellationToken)
    {
        Record($"GetArtifactContent {projectId}|{artifactId}", cancellationToken);
        return Task.FromResult(ArtifactContents.GetValueOrDefault(artifactId) ?? new ArtifactContentDto("application/octet-stream", Problem: "Not found."));
    }

    /// <inheritdoc />
    public Task PinArtifactAsync(Guid projectId, string artifactId, bool pinned, CancellationToken cancellationToken)
    {
        Record($"PinArtifact {projectId}|{artifactId}|{pinned}", cancellationToken);
        var index = Artifacts.FindIndex(item => item.Id == artifactId);
        if (index >= 0)
        {
            Artifacts[index] = Artifacts[index] with { Pinned = pinned };
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeleteArtifactAsync(Guid projectId, string artifactId, CancellationToken cancellationToken)
    {
        Record($"DeleteArtifact {projectId}|{artifactId}", cancellationToken);
        Artifacts.RemoveAll(item => item.Id == artifactId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<DecisionsDto> GetDecisionsAsync(Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        Record($"GetDecisions {projectId}|{workflowId}", cancellationToken);
        return Task.FromResult(new DecisionsDto([.. Decisions]));
    }
}
