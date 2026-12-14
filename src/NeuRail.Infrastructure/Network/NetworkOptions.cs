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
}
