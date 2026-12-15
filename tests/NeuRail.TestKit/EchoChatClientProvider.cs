using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.TestKit;

/// <summary>
/// Answers every credential with Core's <see cref="EchoChatClient"/>, so chat widgets run offline and
/// deterministically in tests. It records which credentials were asked for.
/// </summary>
public sealed class EchoChatClientProvider : IChatClientProvider
{
    private readonly List<CredentialRef> _requests = [];

    /// <summary>The credentials asked for so far, in order.</summary>
    public IReadOnlyList<CredentialRef> Requests => _requests;

    /// <inheritdoc />
    public Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Add(credential);
        return Task.FromResult<IChatClient>(new EchoChatClient());
    }
}
