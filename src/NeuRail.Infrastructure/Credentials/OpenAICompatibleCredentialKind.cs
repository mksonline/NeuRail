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
    protected override async Task<CredentialTestResult> ProbeAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        using var client = CreateHttpClient(values);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("models", UriKind.Relative));
        if (NonEmpty(values.Get(ApiKeyField)) is { } key)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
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
