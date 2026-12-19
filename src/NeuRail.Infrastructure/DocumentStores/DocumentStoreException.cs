namespace NeuRail.Infrastructure.DocumentStores;

/// <summary>Why a document store refused or failed a request.</summary>
public enum DocumentStoreError
{
    /// <summary>The path breaks the path rules (<see cref="StorePaths"/>).</summary>
    InvalidPath,

    /// <summary>The store's rules don't allow it: a subfolder, a hidden file, a file type, a link or adding to a read-only store.</summary>
    NotAllowed,

    /// <summary>The folder or file doesn't exist.</summary>
    NotFound,

    /// <summary>The file is larger than the limit.</summary>
    TooLarge,

    /// <summary>A file of that name exists; stores never overwrite.</summary>
    AlreadyExists,

    /// <summary>The store needs connecting, or connecting again (OneDrive).</summary>
    NotConnected,

    /// <summary>The store can't be reached: its root is gone from the configuration, or the provider failed.</summary>
    Unavailable,
}

/// <summary>
/// A document store refused or failed a request. The message is shown to the user: it names paths inside the store
/// only, never the server's path, a token or a provider's own error text.
/// </summary>
/// <param name="error">Why.</param>
/// <param name="message">What to tell the user.</param>
public sealed class DocumentStoreException(DocumentStoreError error, string message) : Exception(message)
{
    /// <summary>Why the store refused or failed.</summary>
    public DocumentStoreError Error { get; } = error;
}
