using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NeuRail.Core.Security;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// The last stop of a call to Claude (R7.1, DEC-137). On the way out it replaces every header with the few the API needs
/// and the credential's own key: the library adds whatever <c>ANTHROPIC_CUSTOM_HEADERS</c> holds on the server, which
/// could be another key, and headers that describe the server's system. On the way back it takes the key out of an error,
/// because a gateway may repeat it and the user reads what the error says.
/// </summary>
/// <param name="apiKey">The credential's key.</param>
/// <param name="maxResponseBytes">The most bytes of an answer taken into memory, for Test and a list of models; <see langword="null"/> for a call whose answer is read as it comes.</param>
internal sealed class ClaudeRequestHandler(string apiKey, long? maxResponseBytes = null) : DelegatingHandler
{
    /// <summary>The most bytes of an error that are read: the user sees 300 characters of it.</summary>
    public const int MaxErrorBytes = 100_000;

    /// <summary>The API version the library is written for. Check it when the package is updated.</summary>
    public const string ApiVersion = "2026-10-21";

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("NeuRail", null));
        request.Headers.Add("anthropic-version", ApiVersion);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        // The server may be anybody's: an answer over the limit ends here, as a failed request, whatever the library would read.
        if ((response.IsSuccessStatusCode ? maxResponseBytes : MaxErrorBytes) is { } limit)
        {
            await response.Content.LoadIntoBufferAsync(limit, cancellationToken).ConfigureAwait(false);
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var clean = body.Replace(apiKey, SecretText.Mask, StringComparison.Ordinal)
                .Replace(JsonEncodedText.Encode(apiKey).ToString(), SecretText.Mask, StringComparison.Ordinal);
            response.Content.Dispose();
            response.Content = new StringContent(clean, Encoding.UTF8, "application/json");
        }

        return response;
    }
}
