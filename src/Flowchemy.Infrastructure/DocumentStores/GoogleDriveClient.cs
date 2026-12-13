using System.Text.Json;
using Flowchemy.Infrastructure.Data;
using Microsoft.Extensions.Options;

namespace Flowchemy.Infrastructure.DocumentStores;

/// <summary>
/// Talks to Google's OAuth service and the Google Drive API v3 over plain HTTPS with .NET's HttpClient, no SDK (owner
/// decision Q15, following DEC-043's OneDrive pattern), on the shared <see cref="CloudDriveClient"/>. A store that only
/// reads asks for <see cref="ReadScope"/>; one that adds files asks for <see cref="ReadWriteScope"/>, since Google has
/// no narrower scope that writes into an existing folder.
/// </summary>
/// <param name="http">The client, from <see cref="HttpClientName"/>.</param>
/// <param name="options">The document store settings.</param>
public sealed class GoogleDriveClient(HttpClient http, IOptions<DocumentStoreOptions> options) : CloudDriveClient(http)
{
    /// <summary>The named HttpClient.</summary>
    public const string HttpClientName = "Flowchemy.GoogleDrive";

    /// <summary>The scope of a store that only reads.</summary>
    public const string ReadScope = "https://www.googleapis.com/auth/drive.readonly";

    /// <summary>The scope of a store that adds files.</summary>
    public const string ReadWriteScope = "https://www.googleapis.com/auth/drive";

    private readonly GoogleDriveOptions _app = options.Value.GoogleDrive;

    /// <inheritdoc />
    public override DocumentStoreKind Kind => DocumentStoreKind.GoogleDrive;

    /// <inheritdoc />
    public override string ServiceName => "Google Drive";

    /// <inheritdoc />
    public override bool IsConfigured => _app.IsConfigured;

    /// <summary>The upload API's base address.</summary>
    public Uri UploadBase => _app.UploadBase;

    /// <inheritdoc />
    protected override Uri ApiBase => _app.ApiBase;

    /// <inheritdoc />
    public override Uri AuthorizeUri(string state, string codeChallenge, string redirectUri, bool allowAdding)
    {
        // access_type=offline asks for a refresh token; prompt=consent makes Google send one on every new connection.
        var query = Query(
            ("client_id", _app.ClientId!),
            ("response_type", "code"),
            ("redirect_uri", redirectUri),
            ("scope", allowAdding ? ReadWriteScope : ReadScope),
            ("state", state),
            ("code_challenge", codeChallenge),
            ("code_challenge_method", "S256"),
            ("access_type", "offline"),
            ("prompt", "consent select_account"));
        return new Uri($"{_app.AuthorizeEndpoint}?{query}");
    }

    /// <inheritdoc />
    public override Task<CloudTokens> RedeemCodeAsync(string code, string codeVerifier, string redirectUri, bool allowAdding, CancellationToken cancellationToken) =>
        TokenAsync(
            _app.TokenEndpoint,
            _app.ClientId,
            _app.ClientSecret,
            [("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirectUri), ("code_verifier", codeVerifier)],
            null,
            AllowsAdding,
            cancellationToken);

    /// <inheritdoc />
    public override Task<CloudTokens> RefreshAsync(string refreshToken, bool allowAdding, CancellationToken cancellationToken) =>
        TokenAsync(_app.TokenEndpoint, _app.ClientId, _app.ClientSecret, [("grant_type", "refresh_token"), ("refresh_token", refreshToken)], refreshToken, AllowsAdding, cancellationToken);

    /// <inheritdoc />
    public override async Task<string?> AccountNameAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, "about?fields=user(displayName,emailAddress)", accessToken, null, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        JsonDocument json;
        try
        {
            json = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (DocumentStoreException)
        {
            return null;
        }

        using (json)
        {
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("user", out var user)
                ? Text(user, "displayName") ?? Text(user, "emailAddress")
                : null;
        }
    }

    private static bool AllowsAdding(string scope) => scope.Split(' ').Contains(ReadWriteScope, StringComparer.Ordinal);
}
