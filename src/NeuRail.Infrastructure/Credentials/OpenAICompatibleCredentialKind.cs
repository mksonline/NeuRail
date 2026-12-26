using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Headers;
using NeuRail.Infrastructure.Network;
using Microsoft.Extensions.AI;
using OpenAI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// Any server with the OpenAI chat completions API, hosted (OpenAI, Azure OpenAI-compatible gateways) or local (LM
/// Studio, vLLM, llama.cpp), reached with Microsoft.Extensions.AI.OpenAI (DEC-005).
/// </summary>
/// <param name="httpClients">Creates the guarded HTTP clients.</param>
/// <param name="guard">Checks the base URL.</param>
/// <param name="timeProvider">The clock for the Test timeout.</param>
internal sealed class OpenAICompatibleCredentialKind(IHttpClientFactory httpClients, OutboundRequestGuard guard, TimeProvider timeProvider)
    : HttpCredentialKind(httpClients, guard, timeProvider)
{
    /// <summary>The kind id.</summary>
    public const string KindId = "openai-compatible";

    /// <summary>The id of the API key field.</summary>
    public const string ApiKeyField = "apiKey";

    /// <summary>The id of the organization field.</summary>
    public const string OrganizationField = "organization";

    /// <inheritdoc />
    public override string Id => KindId;

    /// <inheritdoc />
    public override string Name => "OpenAI-compatible";

    /// <inheritdoc />
    public override IReadOnlyList<CredentialField> Fields { get; } =
    [
        new(BaseUrlField, "Base URL") { Required = true, Placeholder = "https://api.openai.com/v1" },
        new(ApiKeyField, "API key") { Secret = true, Description = "Leave it empty for local servers that don't need one." },
        new(OrganizationField, "Organization") { Placeholder = "Optional" },
    ];

    /// <inheritdoc />
    public override IChatClient CreateChatClient(CredentialValues values)
    {
        var client = OpenAiClient(values);
        return new ModelRoutingChatClient(model => client.GetChatClient(model).AsIChatClient());
    }

    /// <inheritdoc />
    public override IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(CredentialValues values)
    {
        var client = OpenAiClient(values);
        return new ModelRoutingEmbeddingGenerator(model => client.GetEmbeddingClient(model).AsIEmbeddingGenerator());
    }

    /// <inheritdoc />
    /// <remarks>What <c>GET models</c> lists, at most <see cref="MaxListedModels"/>; a server that doesn't list them gives none.</remarks>
    public override async Task<IReadOnlyList<string>> ListModelsAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        // The server is someone else's: no more than MaxListBytes is taken into memory, whatever it sends.
        using var client = CreateHttpClient(values, bounded: true);
        using var response = await SendModelsAsync(client, values, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return [];
        }

        // Read as a tree, with a size limit: the server is someone else's.
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (body.Length > MaxModelListLength)
        {
            return [];
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(body);
            return document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty("data", out var data) && data.ValueKind == System.Text.Json.JsonValueKind.Array
                ? [.. data.EnumerateArray()
                    .Select(model => model.ValueKind == System.Text.Json.JsonValueKind.Object && model.TryGetProperty("id", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String ? id.GetString() : null)
                    .OfType<string>()
                    .Where(name => name.Length is > 0 and <= 200)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Take(MaxListedModels)]
                : [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    /// <summary>The most models a list keeps.</summary>
    public const int MaxListedModels = 100;

    /// <summary>The longest answer to <c>GET models</c> that is read, in characters.</summary>
    public const int MaxModelListLength = 1_000_000;

    /// <summary>The most bytes of an answer to <c>GET models</c> that are taken into memory.</summary>
    public const int MaxModelListBytes = 2_000_000;

    private static async Task<HttpResponseMessage> SendModelsAsync(HttpClient client, CredentialValues values, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("models", UriKind.Relative));
        if (NonEmpty(values.Get(ApiKeyField)) is { } key)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task<CredentialTestResult> ProbeAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        using var client = CreateHttpClient(values);
        using var response = await SendModelsAsync(client, values, cancellationToken).ConfigureAwait(false);
        return response.StatusCode switch
        {
            HttpStatusCode.OK => CredentialTestResult.Passed("Connected: the server lists its models."),
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                CredentialTestResult.Failed("The server refused the API key.", "Check the API key, or create a new one with the provider."),
            _ => CredentialTestResult.Failed(
                $"The server answered {(int)response.StatusCode} for {client.BaseAddress}models.",
                "Check the base URL; for OpenAI-compatible servers it usually ends in /v1."),
        };
    }

    private OpenAIClient OpenAiClient(CredentialValues values)
    {
        var options = new OpenAIClientOptions
        {
            Endpoint = BaseUrl(values),
            OrganizationId = NonEmpty(values.Get(OrganizationField)),
            Transport = new HttpClientPipelineTransport(CreateHttpClient(values)),
        };
        return new OpenAIClient(new ApiKeyCredential(NonEmpty(values.Get(ApiKeyField)) ?? "none"), options);
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
