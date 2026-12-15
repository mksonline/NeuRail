using NeuRail.Infrastructure.Credentials;
using Microsoft.Extensions.AI;

namespace NeuRail.Infrastructure.Tests.Credentials;

/// <summary>A credential kind whose chat client fails with whatever the test chooses, to check error translation.</summary>
internal sealed class FakeKind : ICredentialKind
{
    public const string KindId = "fake";

    public Func<Exception>? Failure { get; set; }

    public string Id => KindId;

    public string Name => "Fake";

    public IReadOnlyList<CredentialField> Fields { get; } = [new("token", "Token") { Secret = true }];

    public bool IsLocal(CredentialValues values) => false;

    public IEnumerable<CredentialProblem> Validate(CredentialValues values) => [];

    public IChatClient CreateChatClient(CredentialValues values) => new FailingChatClient(this);

    public Task<CredentialTestResult> TestAsync(CredentialValues values, CancellationToken cancellationToken) =>
        Task.FromResult(CredentialTestResult.Passed($"token={values.Get("token")}"));

    private sealed class FailingChatClient(FakeKind kind) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            kind.Failure is { } failure ? throw failure() : Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "fine")));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
            // Nothing to release.
        }
    }
}
