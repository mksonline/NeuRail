using NeuRail.Core.Services;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>The offline Echo model (DEC-005): no fields, nothing leaves the server, and it always works.</summary>
internal sealed class EchoCredentialKind : ICredentialKind
{
    /// <summary>The kind id.</summary>
    public const string KindId = "echo";

    /// <inheritdoc />
    public string Id => KindId;

    /// <inheritdoc />
    public bool NeedsModel => false;

    /// <inheritdoc />
    public string Name => "Echo (offline)";

    /// <inheritdoc />
    public IReadOnlyList<CredentialField> Fields { get; } = [];

    /// <inheritdoc />
    public bool IsLocal(CredentialValues values) => true;

    /// <inheritdoc />
    public IEnumerable<CredentialProblem> Validate(CredentialValues values) => [];

    /// <inheritdoc />
    public IChatClient CreateChatClient(CredentialValues values) => new EchoChatClient();

    /// <inheritdoc />
    /// <remarks>Word hashing, offline (<see cref="HashingEmbeddingGenerator"/>).</remarks>
    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(CredentialValues values) => new HashingEmbeddingGenerator();

    /// <inheritdoc />
    public Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken) =>
        Task.FromResult(CredentialTestResult.Passed("Echo works offline: it answers with the prompt it receives."));
}
