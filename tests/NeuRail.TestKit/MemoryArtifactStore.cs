using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;

namespace NeuRail.TestKit;

/// <summary>An <see cref="IArtifactStore"/> in memory for widget tests (DEC-092): artifacts by key, and every put in order.</summary>
public sealed class MemoryArtifactStore : IArtifactStore
{
    private readonly Dictionary<string, (ArtifactRef Artifact, byte[] Content)> _byKey = new(StringComparer.Ordinal);
    private readonly List<(ArtifactRef Artifact, byte[] Content)> _all = [];

    /// <summary>The drafts kept, in order.</summary>
    public List<ArtifactDraft> Puts { get; } = [];

    /// <summary>The files kept in the Files folder (DEC-099), in order.</summary>
    public IReadOnlyList<ArtifactRef> Files => [.. _all.Select(kept => kept.Artifact).Where(artifact => artifact.Folder == ArtifactFolder.Files)];

    /// <summary>A kept file's bytes.</summary>
    /// <param name="file">The file link a widget output.</param>
    /// <returns>Its content.</returns>
    public byte[] Bytes(FileLink file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return _all.FindLast(kept => kept.Artifact.Id == file.Id).Content ?? throw new InvalidOperationException($"No file {file.Name}.");
    }

    /// <summary>A kept file's content as UTF-8 text (a byte-order mark kept as U+FEFF).</summary>
    /// <param name="file">The file link a widget output.</param>
    /// <returns>Its text.</returns>
    public string Text(FileLink file) => Encoding.UTF8.GetString(Bytes(file));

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
            Sensitivity = draft.Sensitivity,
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
        var found = _all.FindLast(kept => kept.Artifact.Id == artifact.Id);
        return found.Content is null
            ? throw new FileNotFoundException("This store has no such artifact.")
            : Task.FromResult<Stream>(new MemoryStream(found.Content, writable: false));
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
