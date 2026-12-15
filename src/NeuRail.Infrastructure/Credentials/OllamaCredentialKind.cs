using NeuRail.Infrastructure.Network;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>A local Ollama server, reached with OllamaSharp (DEC-005).</summary>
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
    /// <remarks>Ollama runs on the user's own machine or network, so it always counts as local (<c>docs/SECURITY.md</c> §4).</remarks>
    public override bool IsLocal(CredentialValues values) => true;

    /// <inheritdoc />
    public override IChatClient CreateChatClient(CredentialValues values) => new OllamaApiClient(CreateHttpClient(values));

    /// <inheritdoc />
    protected override async Task<CredentialTestResult> ProbeAsync(CredentialValues values, CancellationToken cancellationToken)
    {
        using var client = new OllamaApiClient(CreateHttpClient(values));
        var models = (await client.ListLocalModelsAsync(cancellationToken).ConfigureAwait(false)).Count();
        return models == 0
            ? CredentialTestResult.Passed("Connected to Ollama. No models are installed yet; install one with: ollama pull llama3.2")
            : CredentialTestResult.Passed($"Connected to Ollama: {models} model(s) installed.");
    }
}
