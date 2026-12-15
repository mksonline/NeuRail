namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A passage of a document store's file in the store's search index: its text, where it came from and its embedding
/// (R2.1, Q3). Deleting the store deletes its chunks.
/// </summary>
public sealed class SearchChunk : IWorkspaceOwned
{
    /// <summary>The longest location text, such as <c>Sheet: Q3, rows 21–40</c>.</summary>
    public const int MaxLocationLength = 128;

    /// <summary>The length of <see cref="FileHash"/>: SHA-256 as hex.</summary>
    public const int FileHashLength = 64;

    /// <summary>The row id.</summary>
    public long Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The store the file belongs to.</summary>
    public Guid StoreId { get; set; }

    /// <summary>The file's path inside the store, with <c>/</c> separators.</summary>
    public required string Path { get; set; }

    /// <summary>The SHA-256 of the file's content when it was indexed; a Refresh skips files whose hash is unchanged.</summary>
    public required string FileHash { get; set; }

    /// <summary>The chunk's position in the file, from 0.</summary>
    public int Ordinal { get; set; }

    /// <summary>Where in the file, such as <c>Page 3</c>; <see langword="null"/> when unknown.</summary>
    public string? Location { get; set; }

    /// <summary>The passage.</summary>
    public required string Text { get; set; }

    /// <summary>The embedding: unit-length 32-bit floats, little-endian.</summary>
    public required byte[] Vector { get; set; }
}
