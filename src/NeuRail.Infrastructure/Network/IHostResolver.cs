using System.Net;

namespace NeuRail.Infrastructure.Network;

/// <summary>Resolves host names for the outbound request guard; tests replace it to avoid the network.</summary>
public interface IHostResolver
{
    /// <summary>Resolves a host name to its addresses.</summary>
    /// <param name="host">The host name.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The addresses, possibly empty.</returns>
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}
