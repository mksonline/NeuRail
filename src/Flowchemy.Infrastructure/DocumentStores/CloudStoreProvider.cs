using System.Net;
using System.Text.Json;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.Vaults;
using Microsoft.Extensions.Options;

namespace Flowchemy.Infrastructure.DocumentStores;

/// <summary>
/// What the OneDrive and Google Drive providers share (rule of two): an access token from the store's encrypted
/// refresh token, kept renewed in the database; the mapping of the service's answers to store errors; and the largest
/// file a store adds through the service's simple upload.
/// </summary>
/// <param name="client">The service's client.</param>
/// <param name="vault">Decrypts and encrypts the refresh token.</param>
/// <param name="db">The workspace-scoped database, to keep a renewed refresh token.</param>
/// <param name="options">The document store settings.</param>
public abstract class CloudStoreProvider(CloudDriveClient client, DocumentStoreVault vault, FlowchemyDbContext db, IOptions<DocumentStoreOptions> options)
    : DocumentStoreProvider(options)
{
    /// <summary>The largest file a store adds in one simple upload.</summary>
    public const long MaxAddBytes = 4 * 1024 * 1024;

    /// <summary>The service's client.</summary>
    protected CloudDriveClient Client => client;

    /// <inheritdoc />
    public override bool Handles(DocumentStoreKind kind) => kind == client.Kind;

    /// <summary>A fresh access token for the store, renewing the stored refresh token when the service does.</summary>
    /// <param name="store">The store.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The access token.</returns>
    /// <exception cref="DocumentStoreException">The store isn't connected, or the service refused the grant.</exception>
    protected async Task<string> AccessTokenAsync(DocumentStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (store.ProtectedToken is null)
        {
            throw new DocumentStoreException(DocumentStoreError.NotConnected, $"Connect this store to {client.ServiceName} first.");
        }

        string refreshToken;
        try
        {
            refreshToken = vault.Unprotect(store.ProtectedToken);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new DocumentStoreException(DocumentStoreError.NotConnected, "This server can't read the store's connection (its key ring changed): connect again.");
        }

        var tokens = await client.RefreshAsync(refreshToken, store.CanAdd && store.TokenAllowsAdding, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(tokens.RefreshToken, refreshToken, StringComparison.Ordinal))
        {
            store.ProtectedToken = vault.Protect(tokens.RefreshToken);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return tokens.AccessToken;
    }

    /// <summary>Refuses an answer that isn't a success: 401 and 403 ask to connect again.</summary>
    /// <param name="response">The answer.</param>
    /// <exception cref="DocumentStoreException">The answer isn't a success.</exception>
    protected void Check(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new DocumentStoreException(DocumentStoreError.NotConnected, $"{client.ServiceName} refused the connection: connect this store again.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new DocumentStoreException(DocumentStoreError.Unavailable, $"{client.ServiceName} answered {(int)response.StatusCode}.");
        }
    }

    /// <summary>Reads a JSON answer with the size cap.</summary>
    /// <param name="response">The answer.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The JSON; the caller disposes it.</returns>
    protected static Task<JsonDocument> JsonAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        CloudDriveClient.ReadJsonAsync(response, cancellationToken);

    /// <summary>A path for messages: <c>/</c> for the top.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The text to show.</returns>
    protected static string Shown(string path) => string.IsNullOrEmpty(path) ? "/" : path;
}
