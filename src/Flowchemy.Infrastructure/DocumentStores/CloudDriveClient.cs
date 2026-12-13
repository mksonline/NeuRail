using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Flowchemy.Infrastructure.Data;

namespace Flowchemy.Infrastructure.DocumentStores;

/// <summary>The tokens a cloud drive's sign-in service gives.</summary>
/// <param name="AccessToken">The short-lived access token.</param>
/// <param name="RefreshToken">The refresh token: a renewed one, or the one sent when the service keeps it.</param>
/// <param name="AllowsAdding">Whether the granted scopes allow adding files.</param>
public sealed record CloudTokens(string AccessToken, string RefreshToken, bool AllowsAdding);

/// <summary>
/// What OneDrive and Google Drive share (rule of two, Q15, Q20): the OAuth authorization code flow with PKCE against
/// the provider's sign-in service, the token requests with the app's id and secret, authorized calls to its API over
/// plain HTTPS with <see cref="HttpClient"/>, and JSON answers read with a size cap. No provider SDK. Errors never
/// carry the provider's text, which may echo a token or a code.
/// </summary>
/// <param name="http">The HTTP client: a named client with a timeout.</param>
public abstract class CloudDriveClient(HttpClient http)
{
    /// <summary>The largest JSON answer read; a larger one is refused.</summary>
    public const int MaxJsonBytes = 4 * 1024 * 1024;

    /// <summary>The kind of store this client serves.</summary>
    public abstract DocumentStoreKind Kind { get; }

    /// <summary>The service's name in messages, such as <c>OneDrive</c>.</summary>
    public abstract string ServiceName { get; }

    /// <summary>Whether the owner's app is configured on this server.</summary>
    public abstract bool IsConfigured { get; }

    /// <summary>The address of the provider's sign-in page for a new connection.</summary>
    /// <param name="state">The one-time state.</param>
    /// <param name="codeChallenge">The PKCE challenge (S256).</param>
    /// <param name="redirectUri">This server's callback address.</param>
    /// <param name="allowAdding">Whether to ask for adding files too.</param>
    /// <returns>The address.</returns>
    public abstract Uri AuthorizeUri(string state, string codeChallenge, string redirectUri, bool allowAdding);

    /// <summary>Redeems an authorization code.</summary>
    /// <param name="code">The code.</param>
    /// <param name="codeVerifier">The PKCE verifier.</param>
    /// <param name="redirectUri">The redirect URI of the sign-in.</param>
    /// <param name="allowAdding">Whether the sign-in asked for adding files.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The tokens.</returns>
    public abstract Task<CloudTokens> RedeemCodeAsync(string code, string codeVerifier, string redirectUri, bool allowAdding, CancellationToken cancellationToken);

    /// <summary>Gets a new access token with a refresh token.</summary>
    /// <param name="refreshToken">The refresh token.</param>
    /// <param name="allowAdding">Whether to keep the adding scope.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The tokens; <see cref="CloudTokens.RefreshToken"/> differs when the service renewed it.</returns>
    public abstract Task<CloudTokens> RefreshAsync(string refreshToken, bool allowAdding, CancellationToken cancellationToken);

    /// <summary>The connected account's display name, or <see langword="null"/> when it can't be read.</summary>
    /// <param name="accessToken">An access token.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The name.</returns>
    public abstract Task<string?> AccountNameAsync(string accessToken, CancellationToken cancellationToken);

    /// <summary>The base address of the provider's API, for relative addresses.</summary>
    protected abstract Uri ApiBase { get; }

    /// <summary>Sends an authorized request to the provider's API.</summary>
    /// <param name="method">The method.</param>
    /// <param name="relativeUri">The address, relative to the API's base, or absolute (an upload address).</param>
    /// <param name="accessToken">The access token.</param>
    /// <param name="content">The body, if any.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The response, headers read; the caller disposes it.</returns>
    /// <exception cref="DocumentStoreException">The service can't be reached.</exception>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string relativeUri, string accessToken, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri(ApiBase, relativeUri)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        try
        {
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw Unreachable();
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Unreachable();
        }
    }

    /// <summary>Reads a JSON answer of at most <see cref="MaxJsonBytes"/>.</summary>
    /// <param name="response">The response.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The JSON; the caller disposes it.</returns>
    /// <exception cref="DocumentStoreException">The answer is too large or isn't JSON.</exception>
    public static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (response.Content.Headers.ContentLength > MaxJsonBytes)
        {
            throw Unreadable();
        }

        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxJsonBytes)
                {
                    throw Unreadable();
                }

                buffer.Write(chunk, 0, read);
            }

            return JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length));
        }
        catch (Exception exception) when (exception is JsonException or HttpRequestException or IOException)
        {
            throw Unreadable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DocumentStoreException(DocumentStoreError.Unavailable, "Flowchemy can't reach the drive right now.");
        }
    }

    /// <summary>The error for a service that can't be reached.</summary>
    /// <returns>The exception to throw.</returns>
    public DocumentStoreException Unreachable() => new(DocumentStoreError.Unavailable, $"Flowchemy can't reach {ServiceName} right now.");

    /// <summary>
    /// Posts a token request with the app's id and secret, and reads the tokens. A 400 or 401 means the grant was
    /// revoked or expired: the store must connect again.
    /// </summary>
    /// <param name="tokenEndpoint">The token endpoint.</param>
    /// <param name="clientId">The app's id.</param>
    /// <param name="clientSecret">The app's secret.</param>
    /// <param name="fields">The grant's fields.</param>
    /// <param name="currentRefreshToken">The refresh token sent, kept when the answer has none (Google keeps it).</param>
    /// <param name="allowsAdding">Whether the granted scope string allows adding files.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The tokens.</returns>
    protected async Task<CloudTokens> TokenAsync(
        Uri tokenEndpoint, string? clientId, string? clientSecret, IEnumerable<(string Name, string Value)> fields, string? currentRefreshToken,
        Func<string, bool> allowsAdding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(allowsAdding);
        if (!IsConfigured)
        {
            throw new DocumentStoreException(DocumentStoreError.Unavailable, $"{ServiceName} isn't set up on this server. Ask the administrator.");
        }

        var form = new FormUrlEncodedContent([new("client_id", clientId!), new("client_secret", clientSecret!), .. fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value))]);
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsync(tokenEndpoint, form, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw Unreachable();
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Unreachable();
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                // invalid_grant and its kin: the grant was revoked, expired or never valid.
                throw new DocumentStoreException(DocumentStoreError.NotConnected, $"{ServiceName} asks to connect this store again.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DocumentStoreException(DocumentStoreError.Unavailable, $"{ServiceName}'s sign-in service answered {(int)response.StatusCode}.");
            }

            using var json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            var root = json.RootElement;
            var access = Text(root, "access_token");
            var refresh = Text(root, "refresh_token") ?? currentRefreshToken;
            if (access is null || refresh is null)
            {
                throw new DocumentStoreException(DocumentStoreError.Unavailable, $"{ServiceName}'s sign-in service gave no usable token.");
            }

            return new CloudTokens(access, refresh, allowsAdding(Text(root, "scope") ?? string.Empty));
        }
    }

    /// <summary>A string property of a JSON object, or <see langword="null"/>.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The property's name.</param>
    /// <returns>Its value.</returns>
    protected internal static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A query string of escaped pairs.</summary>
    /// <param name="pairs">The pairs.</param>
    /// <returns>The query, without <c>?</c>.</returns>
    protected static string Query(params (string Name, string Value)[] pairs) =>
        string.Join('&', pairs.Select(pair => $"{Uri.EscapeDataString(pair.Name)}={Uri.EscapeDataString(pair.Value)}"));

    private static DocumentStoreException Unreadable() => new(DocumentStoreError.Unavailable, "The drive gave an answer Flowchemy can't read.");
}
