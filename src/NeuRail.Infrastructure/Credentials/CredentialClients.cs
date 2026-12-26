using NeuRail.Core.Widgets;

namespace NeuRail.Infrastructure.Credentials;

/// <summary>
/// The clients made from the current workspace's credentials for one request, found by name: it opens each credential
/// once, keeps the client for the request and disposes them all with it. The shared core of the chat and embedding
/// providers.
/// </summary>
/// <typeparam name="T">The kind of client.</typeparam>
/// <param name="connections">Opens a connection by name.</param>
public abstract class CredentialClients<T>(ModelConnections connections) : IDisposable
    where T : class, IDisposable
{
    private readonly Dictionary<string, T> _clients = new(StringComparer.Ordinal);

    /// <summary>Gets the client for a credential, creating it on first use in this request.</summary>
    /// <param name="credential">The credential.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The client; this object owns it.</returns>
    /// <exception cref="WidgetException">The credential doesn't exist, or can't be opened or used for this kind of client.</exception>
    protected async Task<T> GetClientAsync(CredentialRef credential, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = credential.Name ?? string.Empty;
        if (_clients.TryGetValue(name, out var cached))
        {
            return cached;
        }

        var connection = await connections.OpenAsync(name, "Create it under Credentials, or pick another one in the widget.", cancellationToken).ConfigureAwait(false);
        var client = Create(connection.Kind, connection.Values, name);
        _clients.Add(name, client);
        return client;
    }

    /// <summary>Creates the client for an opened credential.</summary>
    /// <param name="kind">The credential's kind.</param>
    /// <param name="values">Its values, secrets included.</param>
    /// <param name="name">Its name, for messages.</param>
    /// <returns>The client.</returns>
    private protected abstract T Create(ICredentialKind kind, CredentialValues values, string name);

    /// <summary>Disposes the clients created for this request.</summary>
    public void Dispose()
    {
        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        _clients.Clear();
        GC.SuppressFinalize(this);
    }
}
