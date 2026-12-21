using System.Collections.Concurrent;
using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;

namespace NeuRail.Engine.Tests;

/// <summary>One in-memory store, "Docs", whose files carry a size and a modified time, as the real stores list them.</summary>
internal sealed class MemoryStores(TimeProvider time) : IDocumentStores
{
    private readonly ConcurrentDictionary<string, (byte[] Content, DateTimeOffset Modified)> _files = new(StringComparer.Ordinal);

    public int Opened { get; private set; }

    /// <summary>The store's label (DEC-099); unknown by default.</summary>
    public Sensitivity? Label { get; set; }

    /// <summary>How often the label was asked for.</summary>
    public int LabelAsked { get; private set; }

    public Task<Sensitivity?> SensitivityAsync(string store, CancellationToken cancellationToken)
    {
        LabelAsked++;
        return Task.FromResult(Label);
    }

    public void Write(string path, string text, DateTimeOffset? modified = null) => _files[path] = (Encoding.UTF8.GetBytes(text), modified ?? time.GetUtcNow());

    public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken)
    {
        if (folder.Length > 0 && !_files.Keys.Any(path => path.StartsWith(folder + "/", StringComparison.Ordinal)))
        {
            throw new WidgetException($"The folder {folder} doesn't exist.");
        }

        var prefix = folder.Length == 0 ? string.Empty : folder + "/";
        IReadOnlyList<StoreItem> items = [.. _files
            .Where(file => file.Key.StartsWith(prefix, StringComparison.Ordinal) && !file.Key[prefix.Length..].Contains('/', StringComparison.Ordinal))
            .OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => new StoreItem(file.Key, false, file.Value.Content.Length) { Modified = file.Value.Modified })];
        return Task.FromResult(items);
    }

    public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken)
    {
        Opened++;
        return _files.TryGetValue(path, out var file) ? Task.FromResult<Stream>(new MemoryStream(file.Content)) : throw new WidgetException($"{path} doesn't exist.");
    }

    public async Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        _files[path] = (copy.ToArray(), time.GetUtcNow());
    }
}

/// <summary>An in-memory <see cref="IArtifactWorkspace"/> and <see cref="ISourceFingerprints"/> that records every call.</summary>
internal sealed class MemoryArtifacts : IArtifactWorkspace, ISourceFingerprints
{
    private readonly ConcurrentDictionary<string, (ArtifactRef Artifact, byte[] Content, ArtifactScope Scope)> _byKey = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _fingerprints = new(StringComparer.Ordinal);

    public ConcurrentQueue<ArtifactUse> Uses { get; } = new();

    public ConcurrentQueue<string> Puts { get; } = new();

    /// <summary>Every artifact kept, in order, with its label.</summary>
    public List<ArtifactRef> Kept { get; } = [];

    public int FingerprintsFound { get; private set; }

    public Task<ArtifactRef?> FindAsync(ArtifactScope scope, string operationKey, CancellationToken cancellationToken) =>
        Task.FromResult(_byKey.TryGetValue(operationKey, out var kept) ? kept.Artifact : null);

    public Task<ArtifactRef?> PutAsync(ArtifactScope scope, ArtifactDraft draft, string? operationKey, CancellationToken cancellationToken)
    {
        var content = draft.Content.ToArray();
        var hash = ArtifactHash.Of(content);
        var artifact = new ArtifactRef(Guid.NewGuid().ToString(), ArtifactNames.FileName(draft.Subject, draft.Kind, draft.Qualifier, hash, draft.MediaType), hash, draft.Folder, draft.Subject, draft.Kind, draft.MediaType, content.Length) { Sensitivity = draft.Sensitivity };
        _byKey[operationKey ?? artifact.Id] = (artifact, content, scope);
        Puts.Enqueue($"{scope.Project.Name}/{scope.NodeId}/{artifact.Name}");
        lock (Kept)
        {
            Kept.Add(artifact);
        }

        return Task.FromResult<ArtifactRef?>(artifact);
    }

    public Task<Stream> OpenReadAsync(ArtifactScope scope, ArtifactRef artifact, CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(_byKey.Values.Single(kept => kept.Artifact.Id == artifact.Id).Content));

    public Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactScope scope, ArtifactQuery query, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ArtifactRef>>([.. _byKey.Values.Where(kept => kept.Scope.NodeId == scope.NodeId).Select(kept => kept.Artifact).Take(query.MaxResults)]);

    public Task RecordUsesAsync(string workspaceId, IReadOnlyList<ArtifactUse> uses, CancellationToken cancellationToken)
    {
        foreach (var use in uses)
        {
            Uses.Enqueue(use);
        }

        return Task.CompletedTask;
    }

    public Task<string?> FindAsync(string workspaceId, SourceFile file, CancellationToken cancellationToken)
    {
        var found = _fingerprints.TryGetValue(Key(workspaceId, file), out var hash) ? hash : null;
        FingerprintsFound += found is null ? 0 : 1;
        return Task.FromResult(found);
    }

    public Task SaveAsync(string workspaceId, SourceFile file, string sha256, CancellationToken cancellationToken)
    {
        _fingerprints[Key(workspaceId, file)] = sha256;
        return Task.CompletedTask;
    }

    private static string Key(string workspaceId, SourceFile file) => $"{workspaceId}|{file.Store}|{file.Path}|{file.Size}|{file.Modified:O}";
}
