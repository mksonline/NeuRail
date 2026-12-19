namespace NeuRail.Web.Client.Api;

/// <summary>A document store's search index (R2.1): its embedding model and how much it holds.</summary>
/// <param name="Credential">The connection that makes the embeddings; <see langword="null"/> when the store has no index.</param>
/// <param name="Model">The embedding model, such as <c>nomic-embed-text</c>.</param>
/// <param name="IndexedAt">When it was last built (UTC); <see langword="null"/> before the first build.</param>
/// <param name="Files">Indexed files.</param>
/// <param name="Chunks">Indexed passages.</param>
public sealed record SearchIndexDto(string? Credential, string? Model, DateTime? IndexedAt, int Files, int Chunks);

/// <summary>The settings of a store's search index.</summary>
/// <param name="Credential">The connection, by name: for a Confidential store, a local one.</param>
/// <param name="Model">The embedding model.</param>
public sealed record SearchIndexInputDto(string? Credential, string? Model);

/// <summary>What a build of a search index did.</summary>
/// <param name="Files">Files the store offers that NeuRail can read.</param>
/// <param name="Indexed">Files read and embedded in this build.</param>
/// <param name="Unchanged">Files skipped because their content hasn't changed.</param>
/// <param name="Removed">Files removed because the store no longer offers them.</param>
/// <param name="Index">The index after the build.</param>
/// <param name="Problems">Files that couldn't be indexed, with the reason.</param>
/// <param name="Seconds">How long the build took.</param>
public sealed record IndexBuildDto(
    int Files, int Indexed, int Unchanged, int Removed, SearchIndexDto Index, IReadOnlyList<IndexFileProblemDto> Problems, double Seconds);

/// <summary>A file a build couldn't index.</summary>
/// <param name="Path">The file; empty for a problem with the whole store.</param>
/// <param name="Message">Why.</param>
public sealed record IndexFileProblemDto(string Path, string Message);
