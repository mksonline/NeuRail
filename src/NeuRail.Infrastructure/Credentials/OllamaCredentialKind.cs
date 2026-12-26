using NeuRail.Infrastructure.Network;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>An Ollama server, reached with OllamaSharp (DEC-005); local only when its base URL is (see <see cref="HttpCredentialKind.IsLocal"/>).</summary>
/// <param name="httpClients">Creates the guarded HTTP clients.</param>
/// <param name="guard">Checks the base URL.</param>
/// <param name="timeProvider">The clock for the Test timeout.</param>
internal sealed class OllamaCredentialKind(IHttpClientFactory httpClients, OutboundRequestGuard guard, TimeProvider timeProvider)
    : HttpCredentialKind(httpClients, guard, timeProvider)
{
    /// <summary>The kind id.</summary>
    public const string KindId = "ollama";

    /// <inheritdoc />
    public override string Id => KindId;

    /// <inheritdoc />
    public override string Name => "Ollama";

    /// <inheritdoc />
    public override IReadOnlyList<CredentialField> Fields { get; } =
    [
        new(BaseUrlField, "Base URL")
        {
            Required = true,
            Placeholder = "http://localhost:11434",
            DefaultValue = "http://localhost:11434",
            Description = "When NeuRail runs in Docker, use http://host.docker.internal:11434.",
        },
    ];

    /// <inheritdoc />
    public override IChatClient CreateChatClient(CredentialValues values) => new OllamaApiClient(CreateHttpClient(values));

    /// <inheritdoc />
    public override IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(CredentialValues values) =>
        new OllamaApiClient(CreateHttpClient(values));

    /// <inheritdoc />
    /// <remarks>The models installed on the server.</remarks>
    public override async Task<IReadOnlyList<string>> ListModelsAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        using var client = new OllamaApiClient(CreateHttpClient(values, bounded: true));
        return [.. (await client.ListLocalModelsAsync(cancellationToken).ConfigureAwait(false)).Select(model => model.Name).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <inheritdoc />
    protected override async Task<CredentialTestResult> ProbeAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        using var client = new OllamaApiClient(CreateHttpClient(values, bounded: true));
        var models = (await client.ListLocalModelsAsync(cancellationToken).ConfigureAwait(false)).Count();
        return models == 0
            ? CredentialTestResult.Passed("Connected to Ollama. No models are installed yet; install one with: ollama pull llama3.2")
            : CredentialTestResult.Passed($"Connected to Ollama: {models} model(s) installed.");
    }
}
