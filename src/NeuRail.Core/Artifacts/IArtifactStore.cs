namespace NeuRail.Core.Artifacts;

/// <summary>
/// A widget's artifact store (spec §12, DEC-092), from <c>IWidgetContext.Artifacts</c>: scoped to the project, workflow
/// and widget that define the work, and to the run. Every artifact is a cache entry: a widget looks for an artifact by
/// its <see cref="ArtifactKey"/> before it does the work, and keeps what it made. The store records each use itself
/// (reused, read, produced) for lineage and retention. Files never change after they are written.
/// </summary>
public interface IArtifactStore
{
    /// <summary>Finds the artifact this widget made earlier under a key, in any run or session.</summary>
    /// <param name="key">The key.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The artifact, or <see langword="null"/> when none was kept (or the store keeps nothing).</returns>
    Task<ArtifactRef?> TryGetAsync(ArtifactKey key, CancellationToken cancellationToken);

    /// <summary>Keeps an artifact. The same content kept twice is one file.</summary>
    /// <param name="draft">The artifact.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The kept artifact, or <see langword="null"/> when the store declines to keep it: it keeps nothing, the
    /// content looks like a secret, or it is over a size cap. The widget goes on with what it made either way.</returns>
    /// <exception cref="ArgumentException">The draft's names break a rule (<see cref="ArtifactNames.Problem"/>).</exception>
    Task<ArtifactRef?> PutAsync(ArtifactDraft draft, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a kept artifact for reading: one of this widget's, or one another widget of the same project and workflow
    /// kept and handed over through a port (such as a deck package's <c>Pieces</c>, DEC-097).
    /// </summary>
    /// <param name="artifact">The artifact, from <see cref="TryGetAsync"/>, <see cref="PutAsync"/>, <see cref="ListAsync"/> or an upstream widget's output.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Its bytes; the caller disposes the stream.</returns>
    /// <exception cref="FileNotFoundException">The project's workflow has no such artifact, or its file is gone.</exception>
    Task<Stream> OpenReadAsync(ArtifactRef artifact, CancellationToken cancellationToken);

    /// <summary>Lists this widget's kept artifacts, newest first.</summary>
    /// <param name="query">Which ones.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The artifacts.</returns>
    Task<IReadOnlyList<ArtifactRef>> ListAsync(ArtifactQuery query, CancellationToken cancellationToken);
}
