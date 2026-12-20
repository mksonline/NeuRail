using NeuRail.Core.Artifacts;

namespace NeuRail.TestKit;

/// <summary>An <see cref="IArtifactStore"/> in memory for widget tests (DEC-092): artifacts by key, and every put in order.</summary>
public sealed class MemoryArtifactStore : IArtifactStore
{
    private readonly Dictionary<string, (ArtifactRef Artifact, byte[] Content)> _byKey = new(StringComparer.Ordinal);
    private readonly List<(ArtifactRef Artifact, byte[] Content)> _all = [];

    /// <summary>The drafts kept, in order.</summary>
    public List<ArtifactDraft> Puts { get; } = [];

    /// <inheritdoc />
    public Task<ArtifactRef?> TryGetAsync(ArtifactKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Task.FromResult(_byKey.TryGetValue(key.Value, out var kept) ? kept.Artifact : null);
    }

    /// <inheritdoc />
    public Task<ArtifactRef?> PutAsync(ArtifactDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var content = draft.Content.ToArray();
        var hash = ArtifactHash.Of(content);
        var artifact = new ArtifactRef(
            Guid.NewGuid().ToString(), ArtifactNames.FileName(draft.Subject, draft.Kind, draft.Qualifier, hash, draft.MediaType), hash, draft.Folder, draft.Subject, draft.Kind, draft.MediaType, content.Length)
        {
            Qualifier = draft.Qualifier,
        };
        Puts.Add(draft);
        _all.Add((artifact, content));
        if (draft.Key is { } key)
        {
            _byKey[key.Value] = (artifact, content);
        }

        return Task.FromResult<ArtifactRef?>(artifact);
    }

    /// <inheritdoc />
    public Task<Stream> OpenReadAsync(ArtifactRef artifact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        return Task.FromResult<Stream>(new MemoryStream(_all.Last(kept => kept.Artifact.Id == artifact.Id).Content, writable: false));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        IReadOnlyList<ArtifactRef> found = [.. _all.Select(kept => kept.Artifact)
            .Where(artifact => (query.Folder is null || artifact.Folder == query.Folder) && (query.Kind is null || artifact.Kind == query.Kind) && (query.Subject is null || artifact.Subject == query.Subject))
            .Reverse()
            .Take(query.MaxResults)];
        return Task.FromResult(found);
    }
}
