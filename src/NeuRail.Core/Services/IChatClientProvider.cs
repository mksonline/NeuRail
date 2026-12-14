using NeuRail.Core.Widgets;
using Microsoft.Extensions.AI;

namespace NeuRail.Core.Services;

/// <summary>Gives widgets a chat client for a credential, so widgets never handle secrets or create HTTP clients.</summary>
public interface IChatClientProvider
{
    /// <summary>Gets the chat client for a credential. The provider owns the client: use it, but don't dispose it.</summary>
    /// <param name="credential">The credential the widget references.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The chat client.</returns>
    /// <exception cref="WidgetException">The credential doesn't exist or can't create a chat client.</exception>
    Task<IChatClient> GetAsync(CredentialRef credential, CancellationToken cancellationToken);
}
