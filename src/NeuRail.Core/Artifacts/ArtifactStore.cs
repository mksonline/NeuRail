using System.Text;
using System.Text.Json.Nodes;

namespace NeuRail.Core.Artifacts;

/// <summary>Helpers for <see cref="IArtifactStore"/>: the store that keeps nothing, and JSON and text reads and writes.</summary>
public static class ArtifactStore
{
    /// <summary>
    /// The store of a context that keeps no artifacts, such as one written before <c>IWidgetContext.Artifacts</c>: it finds
    /// nothing and keeps nothing, so a widget does all its work each time.
    /// </summary>
    public static IArtifactStore None { get; } = new NoArtifactStore();

    /// <summary>Finds an artifact by its key and reads it as JSON.</summary>
    /// <param name="store">The store.</param>
    /// <param name="key">The key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The artifact and its JSON, or <see langword="null"/> when none is kept or it can't be read as JSON.</returns>
    public static async Task<(ArtifactRef Artifact, JsonNode? Content)?> TryGetJsonAsync(this IArtifactStore store, ArtifactKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (await store.TryGetAsync(key, cancellationToken).ConfigureAwait(false) is not { } artifact)
        {
            return null;
        }

        try
        {
            return (artifact, JsonNode.Parse(await store.ReadTextAsync(artifact, cancellationToken).ConfigureAwait(false)));
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or FileNotFoundException)
        {
            // A file removed or damaged by hand is a miss: the widget makes it again.
            return null;
        }
    }

    /// <summary>Finds an artifact by its key and reads it as text.</summary>
    /// <param name="store">The store.</param>
    /// <param name="key">The key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The text, or <see langword="null"/> when none is kept or its file is gone.</returns>
    public static async Task<string?> TryGetTextAsync(this IArtifactStore store, ArtifactKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (await store.TryGetAsync(key, cancellationToken).ConfigureAwait(false) is not { } artifact)
        {
            return null;
        }

        try
        {
            return await store.ReadTextAsync(artifact, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Reads an artifact as UTF-8 text.</summary>
    /// <param name="store">The store.</param>
    /// <param name="artifact">The artifact.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The text.</returns>
    /// <exception cref="FileNotFoundException">The store has no such artifact.</exception>
    public static async Task<string> ReadTextAsync(this IArtifactStore store, ArtifactRef artifact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var stream = await store.OpenReadAsync(artifact, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class NoArtifactStore : IArtifactStore
    {
        public Task<ArtifactRef?> TryGetAsync(ArtifactKey key, CancellationToken cancellationToken) => Task.FromResult<ArtifactRef?>(null);

        public Task<ArtifactRef?> PutAsync(ArtifactDraft draft, CancellationToken cancellationToken) =>
            ArtifactNames.Problem(draft) is { } problem ? throw new ArgumentException(problem, nameof(draft)) : Task.FromResult<ArtifactRef?>(null);

        public Task<Stream> OpenReadAsync(ArtifactRef artifact, CancellationToken cancellationToken) =>
            throw new FileNotFoundException("This context keeps no artifacts.");

        public Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactQuery query, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ArtifactRef>>([]);
    }
}
