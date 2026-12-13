using System.Text.Json;
using Flowchemy.Infrastructure.Data;
using Microsoft.Extensions.Options;

namespace Flowchemy.Infrastructure.DocumentStores;

/// <summary>
/// Talks to the Microsoft identity platform and Microsoft Graph over plain HTTPS with .NET's HttpClient, no SDK (owner
/// decision Q20): the OAuth authorization code flow with PKCE, token refresh and Graph calls, on the shared
/// <see cref="CloudDriveClient"/>.
/// </summary>
/// <param name="http">The client, from <see cref="HttpClientName"/>.</param>
/// <param name="options">The document store settings.</param>
public sealed class OneDriveClient(HttpClient http, IOptions<DocumentStoreOptions> options) : CloudDriveClient(http)
{
    /// <summary>The named HttpClient.</summary>
    public const string HttpClientName = "Flowchemy.OneDrive";

    /// <summary>The scope of a store that only reads.</summary>
    public const string ReadScope = "offline_access Files.Read";

    /// <summary>The scope of a store that adds files.</summary>
    public const string ReadWriteScope = "offline_access Files.ReadWrite";

    private readonly OneDriveOptions _app = options.Value.OneDrive;

    /// <inheritdoc />
    public override DocumentStoreKind Kind => DocumentStoreKind.OneDrive;

    /// <inheritdoc />
    public override string ServiceName => "OneDrive";

    /// <inheritdoc />
    public override bool IsConfigured => _app.IsConfigured;

    /// <inheritdoc />
    protected override Uri ApiBase => _app.GraphBase;

    private Uri TokenEndpoint => new(_app.AuthorityHost, $"{Uri.EscapeDataString(_app.Tenant)}/oauth2/v2.0/token");

    /// <inheritdoc />
    public override Uri AuthorizeUri(string state, string codeChallenge, string redirectUri, bool allowAdding)
    {
        var query = Query(
            ("client_id", _app.ClientId!),
            ("response_type", "code"),
            ("redirect_uri", redirectUri),
            ("response_mode", "query"),
            ("scope", allowAdding ? ReadWriteScope : ReadScope),
            ("state", state),
            ("code_challenge", codeChallenge),
            ("code_challenge_method", "S256"),
            ("prompt", "select_account"));
        return new Uri(_app.AuthorityHost, $"{Uri.EscapeDataString(_app.Tenant)}/oauth2/v2.0/authorize?{query}");
    }

    /// <inheritdoc />
    public override Task<CloudTokens> RedeemCodeAsync(string code, string codeVerifier, string redirectUri, bool allowAdding, CancellationToken cancellationToken) =>
        TokenAsync(
            TokenEndpoint,
            _app.ClientId,
            _app.ClientSecret,
            [("grant_type", "authorization_code"), ("code", code), ("redirect_uri", redirectUri), ("code_verifier", codeVerifier), ("scope", allowAdding ? ReadWriteScope : ReadScope)],
            null,
            AllowsAdding,
            cancellationToken);

    /// <inheritdoc />
    public override Task<CloudTokens> RefreshAsync(string refreshToken, bool allowAdding, CancellationToken cancellationToken) =>
        TokenAsync(
            TokenEndpoint,
            _app.ClientId,
            _app.ClientSecret,
            [("grant_type", "refresh_token"), ("refresh_token", refreshToken), ("scope", allowAdding ? ReadWriteScope : ReadScope)],
            null,
            AllowsAdding,
            cancellationToken);

    /// <inheritdoc />
    public override async Task<string?> AccountNameAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, "me/drive?$select=owner", accessToken, null, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        // The name is only shown with the store: an answer Flowchemy can't read leaves it out.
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
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("owner", out var owner)
                && owner.TryGetProperty("user", out var user)
                ? Text(user, "displayName")
                : null;
        }
    }

    private static bool AllowsAdding(string scope) => scope.Split(' ').Any(part => part.EndsWith("Files.ReadWrite", StringComparison.OrdinalIgnoreCase));
}
