using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Web.Tests.Api;

/// <summary>A chat model that isn't there until the test lets it be: a run with a model step is held at that step.</summary>
internal sealed class HoldingChatClients : IChatClientProvider
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when a run has reached its model step.</summary>
    public Task Entered => _entered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    /// <summary>Lets every waiting and later model step go on.</summary>
    public void Release() => _released.TrySetResult();

    /// <inheritdoc />
    public async Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken)
    {
        _entered.TrySetResult();
        await _released.Task.WaitAsync(cancellationToken);
        return new EchoChatClient();
    }
}
