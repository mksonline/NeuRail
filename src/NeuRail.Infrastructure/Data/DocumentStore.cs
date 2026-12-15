namespace NeuRail.Infrastructure.Data;

/// <summary>
/// A workspace document store (R1.40, owner decision Q20, DEC-043): a named folder that widgets refer to as
/// <c>$store:Name</c>, in a root the administrator allows or in a OneDrive. It reads, or reads and adds, files of its
/// types, and includes subfolders only when allowed.
/// </summary>
public sealed class DocumentStore : IWorkspaceOwned
{
    /// <summary>The longest name; the name rule lives with the reference parser.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>The longest list of file types, as stored.</summary>
    public const int MaxFileTypesLength = 400;

    /// <summary>The longest connected account name.</summary>
    public const int MaxAccountLength = 256;

    /// <summary>The longest embedding model name.</summary>
    public const int MaxModelLength = 128;

    /// <summary>The store id.</summary>
    public Guid Id { get; set; }

    /// <inheritdoc />
    public Guid WorkspaceId { get; set; }

    /// <summary>The name, unique in the workspace whatever its case (the column compares without case).</summary>
    public required string Name { get; set; }

    /// <summary>An optional description, not secret.</summary>
    public string? Description { get; set; }

    /// <summary>Where the files are; it can't change.</summary>
    public DocumentStoreKind Kind { get; set; }

    /// <summary>The root's name for a local or network store (<see cref="DocumentStores.DocumentStoreRoots"/>); <see langword="null"/> for OneDrive.</summary>
    public string? Root { get; set; }

    /// <summary>The store's folder inside its root or drive, <c>/</c> between names; empty for the whole root or drive.</summary>
    public string Folder { get; set; } = string.Empty;

    /// <summary>Whether the store includes the folders inside its folder; otherwise only the files directly in it.</summary>
    public bool IncludeSubfolders { get; set; }

    /// <summary>Whether widgets may add new files (never overwrite or delete); otherwise the store only reads.</summary>
    public bool CanAdd { get; set; }

    /// <summary>The file types the store offers, such as <c>.md,.txt</c>.</summary>
    public string FileTypes { get; set; } = DocumentStores.StorePaths.DefaultFileTypesText;

    /// <summary>A OneDrive store's refresh token, encrypted by <see cref="Vaults.DocumentStoreVault"/>; <see langword="null"/> until connected.</summary>
    public string? ProtectedToken { get; set; }

    /// <summary>The connected OneDrive account's display name.</summary>
    public string? Account { get; set; }

    /// <summary>Whether the OneDrive connection was granted adding files (<c>Files.ReadWrite</c>).</summary>
    public bool TokenAllowsAdding { get; set; }

    /// <summary>
    /// How sensitive the store's content is (R1.55, DEC-048): content from a Confidential store goes only to local
    /// credentials, assistants and hosts, and the run checks every branch before it starts.
    /// </summary>
    public StoreSensitivity Sensitivity { get; set; } = StoreSensitivity.Internal;

    /// <summary>The credential that makes the search index's embeddings, by name; <see langword="null"/> when the store has no index.</summary>
    public string? IndexCredential { get; set; }

    /// <summary>The embedding model of the search index, such as <c>nomic-embed-text</c>.</summary>
    public string? IndexModel { get; set; }

    /// <summary>When the search index was last built or refreshed; <see langword="null"/> before the first build.</summary>
    public DateTime? IndexedAt { get; set; }

    /// <summary>When the store was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the store last changed (UTC).</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>The file types as a list.</summary>
    public IReadOnlyList<string> FileTypeList => FileTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>Where a document store's files are (R1.40, Q20).</summary>
public enum DocumentStoreKind
{
    /// <summary>A folder on the server, inside a local root.</summary>
    Local,

    /// <summary>A folder on a network share the server has mounted, inside a network root.</summary>
    Network,

    /// <summary>A folder in a OneDrive, through Microsoft Graph.</summary>
    OneDrive,

    /// <summary>Files uploaded to the store on the Document Stores page, kept in a folder of the data directory (M7).</summary>
    Uploaded,

    /// <summary>A folder of the signed-in account's Google Drive, over plain HTTPS (Q15, M7).</summary>
    GoogleDrive,
}

/// <summary>How sensitive a document store's content is (R1.55, DEC-048).</summary>
public enum StoreSensitivity
{
    /// <summary>Content anyone may see.</summary>
    Public,

    /// <summary>Content for the workspace; the default.</summary>
    Internal,

    /// <summary>Content that must stay on this machine or network: it goes only to local models and hosts.</summary>
    Confidential,
}
