namespace NeuRail.Infrastructure.Network;

/// <summary>Rules for server-side calls to user-supplied URLs (configuration <c>Flowchemy:Network</c>).</summary>
public sealed class NetworkOptions
{
    /// <summary>
    /// Whether private and loopback addresses are allowed, which a local Ollama needs. <see langword="true"/> by default
    /// for local installs; set it to <see langword="false"/> for shared or cloud deployments. Cloud metadata and
    /// link-local addresses are always blocked.
    /// </summary>
    public bool AllowPrivateNetworks { get; set; } = true;

    /// <summary>
    /// Endpoints, as <c>host:port</c>, that may reach a private or loopback address even when
    /// <see cref="AllowPrivateNetworks"/> is <see langword="false"/>, such as <c>host.docker.internal:11434</c> for an
    /// Ollama on the Docker host. The host is matched by name, ignoring case; cloud metadata and link-local addresses
    /// stay blocked.
    /// </summary>
    public IList<string> AllowedPrivateEndpoints { get; } = [];

    /// <summary>Returns whether an endpoint is one of the <see cref="AllowedPrivateEndpoints"/>.</summary>
    /// <param name="host">The host name or address, as in the URL.</param>
    /// <param name="port">The port.</param>
    /// <returns><see langword="true"/> when the endpoint may reach a private address.</returns>
    public bool IsAllowedPrivateEndpoint(string host, int port)
    {
        ArgumentNullException.ThrowIfNull(host);
        var endpoint = $"{host.Trim('[', ']').TrimEnd('.')}:{port}";
        return AllowedPrivateEndpoints.Any(allowed => string.Equals(allowed.Trim(), endpoint, StringComparison.OrdinalIgnoreCase));
    }
}
