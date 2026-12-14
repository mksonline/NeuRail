using System.Net;

namespace NeuRail.Infrastructure.Network;

/// <summary>Resolves host names with the system's DNS.</summary>
internal sealed class SystemHostResolver : IHostResolver
{
    /// <inheritdoc />
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Dns.GetHostAddressesAsync(host, cancellationToken);
}
