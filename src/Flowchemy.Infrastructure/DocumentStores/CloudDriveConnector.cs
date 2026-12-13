using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flowchemy.Infrastructure.Audit;
using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.Vaults;
using Flowchemy.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace Flowchemy.Infrastructure.DocumentStores;

/// <summary>How a cloud drive sign-in ended.</summary>
public enum CloudConnectOutcome
{
    /// <summary>The store is connected.</summary>
    Connected,

    /// <summary>The user cancelled or Microsoft refused the sign-in.</summary>
    Cancelled,

    /// <summary>The sign-in's state is unknown, used or older than <see cref="CloudSignIns.Lifetime"/>.</summary>
    Expired,

    /// <summary>The code couldn't be redeemed, or the store is gone.</summary>
    Failed,
}

/// <summary>
/// The OneDrive and Google Drive sign-ins in progress (Q15, Q20): one-time states, kept on the server with their PKCE verifier, the store,
/// the workspace and a hash of the starting browser's nonce, for <see cref="Lifetime"/>. Only hashes of the state and
/// the nonce are kept; at most <see cref="MaxPending"/> at once and <see cref="MaxPendingPerWorkspace"/> per
/// workspace. A singleton: the states outlive the request that starts the sign-in.
/// </summary>
/// <param name="timeProvider">The clock.</param>
public sealed class CloudSignIns(TimeProvider timeProvider)
{
    /// <summary>How long a sign-in may take.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>The most sign-ins in progress at once.</summary>
    public const int MaxPending = 200;

    /// <summary>The most sign-ins in progress for one workspace, so one account can't fill the server's slots.</summary>
    public const int MaxPendingPerWorkspace = 5;

    private readonly ConcurrentDictionary<string, CloudSignIn> _pending = new(StringComparer.Ordinal);

    /// <summary>Starts a sign-in for a store, replacing any other in progress for it.</summary>
    /// <param name="signIn">What the callback needs.</param>
    /// <returns>The state to send to the provider.</returns>
    /// <exception cref="DocumentStoreException">Too many sign-ins are in progress.</exception>
    public string Begin(CloudSignIn signIn)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        var now = timeProvider.GetUtcNow();
        foreach (var (key, pending) in _pending)
        {
            if (pending.ExpiresAt <= now || pending.StoreId == signIn.StoreId)
            {
                _pending.TryRemove(key, out _);
            }
        }

        if (_pending.Count >= MaxPending || _pending.Values.Count(pending => pending.WorkspaceId == signIn.WorkspaceId) >= MaxPendingPerWorkspace)
        {
            throw new DocumentStoreException(DocumentStoreError.Unavailable, "Too many drive sign-ins are in progress; try again in a few minutes.");
        }

        var state = Random();
        _pending[Hash(state)] = signIn with { ExpiresAt = now + Lifetime };
        return state;
    }

    /// <summary>
    /// Takes a sign-in back by its state, once, and only in the browser that started it: the nonce from its cookie must
    /// match. A state that arrives in another browser is used up, so a forwarded sign-in link can't connect someone
    /// else's drive to the store.
    /// </summary>
    /// <param name="state">The state the provider sent back.</param>
    /// <param name="browserNonce">The nonce from the starting browser's cookie.</param>
    /// <returns>The sign-in, or <see langword="null"/> when the state is unknown, used, expired or from another browser.</returns>
    public CloudSignIn? Take(string? state, string? browserNonce)
    {
        if (string.IsNullOrEmpty(state) || state.Length > 128 || !_pending.TryRemove(Hash(state), out var signIn) || signIn.ExpiresAt <= timeProvider.GetUtcNow())
        {
            return null;
        }

        return !string.IsNullOrEmpty(browserNonce) && browserNonce.Length <= 128
            && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(signIn.BrowserHash), Convert.FromHexString(Hash(browserNonce)))
                ? signIn
                : null;
    }

    /// <summary>The hash kept for a browser nonce.</summary>
    /// <param name="nonce">The nonce.</param>
    /// <returns>Its SHA-256, hex.</returns>
    public static string HashNonce(string nonce) => Hash(nonce);

    /// <summary>A random value of 256 bits, base64url.</summary>
    /// <returns>The value.</returns>
    public static string Random() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The PKCE challenge of a verifier: its SHA-256, base64url.</summary>
    /// <param name="verifier">The verifier.</param>
    /// <returns>The challenge.</returns>
    public static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string Hash(string state) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>A cloud drive sign-in in progress.</summary>
/// <param name="Kind">The store's kind: OneDrive or Google Drive.</param>
/// <param name="WorkspaceId">The store's workspace.</param>
/// <param name="StoreId">The store.</param>
/// <param name="UserId">Who started it, for the audit entry.</param>
/// <param name="CodeVerifier">The PKCE verifier.</param>
/// <param name="RedirectUri">The redirect URI the sign-in used.</param>
/// <param name="AllowAdding">Whether it asked for adding files.</param>
/// <param name="BrowserHash">The hash of the starting browser's nonce (<see cref="CloudSignIns.HashNonce"/>).</param>
/// <param name="ExpiresAt">When it expires.</param>
public sealed record CloudSignIn(DocumentStoreKind Kind, Guid WorkspaceId, Guid StoreId, string? UserId, string CodeVerifier, string RedirectUri, bool AllowAdding, string BrowserHash, DateTimeOffset ExpiresAt);

/// <summary>
/// Connects OneDrive and Google Drive stores (Q15, Q20): <see cref="Begin"/> sends the user to the provider's sign-in
/// with a one-time state and PKCE, and binds it to the browser with a nonce the caller keeps in a cookie;
/// <see cref="CompleteAsync"/> takes the state back in that browser only, redeems the code and keeps the refresh token
/// encrypted. The callback arrives without Flowchemy's sign-in cookie (SameSite=Strict), so the state says which store,
/// in which workspace, it is for.
/// </summary>
/// <param name="clients">The cloud drive clients, one per kind.</param>
/// <param name="signIns">The sign-ins in progress.</param>
/// <param name="vault">Encrypts the refresh token.</param>
/// <param name="dbOptions">Opens the store's workspace for the callback.</param>
/// <param name="timeProvider">The clock.</param>
public sealed class CloudDriveConnector(
    IEnumerable<CloudDriveClient> clients, CloudSignIns signIns, DocumentStoreVault vault, DbContextOptions<FlowchemyDbContext> dbOptions, TimeProvider timeProvider)
{
    private readonly IReadOnlyList<CloudDriveClient> _clients = [.. clients];

    /// <summary>Whether a kind of store connects through a cloud sign-in.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><see langword="true"/> for OneDrive and Google Drive.</returns>
    public static bool Connects(DocumentStoreKind kind) => kind is DocumentStoreKind.OneDrive or DocumentStoreKind.GoogleDrive;

    /// <summary>Starts connecting a store.</summary>
    /// <param name="store">The OneDrive or Google Drive store, loaded in the caller's workspace.</param>
    /// <param name="userId">Who connects it.</param>
    /// <param name="redirectUri">This server's callback address, as registered for the app.</param>
    /// <param name="browserNonce">A random nonce the caller puts in a cookie of the starting browser.</param>
    /// <returns>The provider's sign-in address.</returns>
    /// <exception cref="DocumentStoreException">The provider isn't set up, or too many sign-ins are in progress.</exception>
    public Uri Begin(DocumentStore store, string? userId, string redirectUri, string browserNonce)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrEmpty(browserNonce);
        var client = For(store.Kind);
        if (!client.IsConfigured)
        {
            throw new DocumentStoreException(DocumentStoreError.Unavailable, $"{client.ServiceName} isn't set up on this server. Ask the administrator.");
        }

        var verifier = CloudSignIns.Random();
        var state = signIns.Begin(new CloudSignIn(store.Kind, store.WorkspaceId, store.Id, userId, verifier, redirectUri, store.CanAdd, CloudSignIns.HashNonce(browserNonce), default));
        return client.AuthorizeUri(state, CloudSignIns.Challenge(verifier), redirectUri, store.CanAdd);
    }

    /// <summary>The client of a kind of store.</summary>
    /// <param name="kind">OneDrive or Google Drive.</param>
    /// <returns>The client.</returns>
    /// <exception cref="InvalidOperationException">No client serves the kind.</exception>
    public CloudDriveClient For(DocumentStoreKind kind) =>
        _clients.FirstOrDefault(client => client.Kind == kind) ?? throw new InvalidOperationException($"No cloud drive client serves {kind} stores.");

    /// <summary>Finishes a sign-in from the provider's answer.</summary>
    /// <param name="kind">The kind of store whose callback was called; a state of another kind is refused.</param>
    /// <param name="state">The state the provider sent back.</param>
    /// <param name="code">The authorization code, when the user agreed.</param>
    /// <param name="error">The provider's error code, when the user cancelled or the sign-in failed.</param>
    /// <param name="browserNonce">The nonce from the calling browser's cookie.</param>
    /// <param name="ipAddress">The caller's address, for the audit entry.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>How it ended and for which kind of store; a sign-in from another browser is <see cref="CloudConnectOutcome.Expired"/>.</returns>
    public async Task<CloudConnectOutcome> CompleteAsync(DocumentStoreKind kind, string? state, string? code, string? error, string? browserNonce, string? ipAddress, CancellationToken cancellationToken)
    {
        var signIn = signIns.Take(state, browserNonce);
        if (signIn is null || signIn.Kind != kind)
        {
            return CloudConnectOutcome.Expired;
        }

        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code) || code.Length > 4096)
        {
            return CloudConnectOutcome.Cancelled;
        }

        await using var db = new FlowchemyDbContext(dbOptions, new FixedWorkspaceContext(signIn.WorkspaceId));
        var store = await db.DocumentStores.FirstOrDefaultAsync(row => row.Id == signIn.StoreId && row.Kind == signIn.Kind, cancellationToken).ConfigureAwait(false);
        if (store is null)
        {
            return CloudConnectOutcome.Failed;
        }

        try
        {
            var client = For(signIn.Kind);
            var tokens = await client.RedeemCodeAsync(code, signIn.CodeVerifier, signIn.RedirectUri, signIn.AllowAdding, cancellationToken).ConfigureAwait(false);
            var account = await client.AccountNameAsync(tokens.AccessToken, cancellationToken).ConfigureAwait(false);
            store.ProtectedToken = vault.Protect(tokens.RefreshToken);
            store.TokenAllowsAdding = tokens.AllowsAdding;
            store.Account = account is { Length: > DocumentStore.MaxAccountLength } ? account[..DocumentStore.MaxAccountLength] : account;
            store.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        }
        catch (Exception exception) when (exception is DocumentStoreException or JsonException or HttpRequestException or IOException)
        {
            // The fixed failure page, whatever went wrong: never an unhandled error.
            return CloudConnectOutcome.Failed;
        }

        await new AuditLog(db, timeProvider).WriteAsync(
            new AuditEntry(AuditEventTypes.DocumentStoreConnected, signIn.UserId, signIn.WorkspaceId, store.Name, ipAddress), cancellationToken).ConfigureAwait(false);
        return CloudConnectOutcome.Connected;
    }
}
