using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Network;

/// <summary>
/// Guards every server-side call to a user-supplied URL against server-side request forgery (<c>docs/SECURITY.md</c>):
/// only http and https; no redirects and no proxy; and the address is checked when the connection is made, which
/// defeats DNS rebinding. Cloud metadata and link-local addresses are always blocked; private and loopback addresses
/// only when <see cref="NetworkOptions.AllowPrivateNetworks"/> is <see langword="false"/>, except for the
/// <see cref="NetworkOptions.AllowedPrivateEndpoints"/>.
/// </summary>
public sealed class OutboundRequestGuard
{
    /// <summary>The name of the guarded <see cref="HttpClient"/> registered with <c>IHttpClientFactory</c>.</summary>
    public const string HttpClientName = "NeuRail.Outbound";

    private static readonly string[] MetadataHostNames =
        ["metadata", "metadata.google.internal", "metadata.goog", "instance-data", "instance-data.ec2.internal"];

    // Always blocked, and checked before the private ranges so it wins when private networks are allowed: "this
    // network", link-local (most cloud metadata lives at 169.254.169.254), multicast, reserved and broadcast; the cloud
    // metadata addresses outside link-local (Alibaba inside the shared range, Azure WireServer, Oracle legacy); IPv6
    // unspecified, link-local, deprecated site-local, multicast, the AWS metadata address and local-use NAT64, whose
    // embedded IPv4 address can't be found reliably.
    private static readonly (IPAddress Network, int PrefixLength)[] BlockedRanges =
    [
        (IPAddress.Parse("0.0.0.0"), 8),
        (IPAddress.Parse("169.254.0.0"), 16),
        (IPAddress.Parse("224.0.0.0"), 4),
        (IPAddress.Parse("240.0.0.0"), 4),
        (IPAddress.Parse("100.100.100.200"), 32),
        (IPAddress.Parse("168.63.129.16"), 32),
        (IPAddress.Parse("192.0.0.192"), 32),
        (IPAddress.Parse("::"), 128),
        (IPAddress.Parse("fe80::"), 10),
        (IPAddress.Parse("fec0::"), 10),
        (IPAddress.Parse("ff00::"), 8),
        (IPAddress.Parse("fd00:ec2::254"), 128),
        (IPAddress.Parse("64:ff9b:1::"), 48),
    ];

    // Allowed only when AllowPrivateNetworks is true: private, shared (CGNAT), loopback and unique local addresses.
    private static readonly (IPAddress Network, int PrefixLength)[] PrivateRanges =
    [
        (IPAddress.Parse("10.0.0.0"), 8),
        (IPAddress.Parse("100.64.0.0"), 10),
        (IPAddress.Parse("127.0.0.0"), 8),
        (IPAddress.Parse("172.16.0.0"), 12),
        (IPAddress.Parse("192.168.0.0"), 16),
        (IPAddress.Parse("::1"), 128),
        (IPAddress.Parse("fc00::"), 7),
    ];

    // NAT64 embeds an IPv4 address in the last four bytes and 6to4 in bytes 2 to 5; check that address instead.
    private static readonly IPAddress Nat64Prefix = IPAddress.Parse("64:ff9b::");
    private static readonly IPAddress SixToFourPrefix = IPAddress.Parse("2002::");

    private readonly IOptions<NetworkOptions> _options;
    private readonly IHostResolver _resolver;

    /// <summary>Creates the guard.</summary>
    /// <param name="options">The network rules.</param>
    /// <param name="resolver">Resolves host names when connecting.</param>
    public OutboundRequestGuard(IOptions<NetworkOptions> options, IHostResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(resolver);
        _options = options;
        _resolver = resolver;
    }

    /// <summary>Checks a user-supplied URL before it is stored or used.</summary>
    /// <param name="text">The URL as the user typed it.</param>
    /// <param name="url">The parsed URL, when it passes.</param>
    /// <param name="problem">What is wrong with it, written for the user, when it doesn't.</param>
    /// <returns><see langword="true"/> when the URL may be used; its address is checked again when connecting.</returns>
    public bool TryCheckUrl(string? text, [NotNullWhen(true)] out Uri? url, [NotNullWhen(false)] out string? problem)
    {
        url = null;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https"))
        {
            problem = "Enter an http or https URL, such as http://localhost:11434.";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            problem = "Don't put a user name or password in the URL; use the credential's secret fields.";
            return false;
        }

        var host = parsed.IdnHost;
        if (MetadataHostNames.Contains(host.TrimEnd('.'), StringComparer.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && !IsAllowed(address, host, parsed.Port)))
        {
            problem = BlockedMessage(host);
            return false;
        }

        url = parsed;
        problem = null;
        return true;
    }

    /// <summary>Returns whether the guard lets a connection reach an address.</summary>
    /// <param name="address">The address.</param>
    /// <returns><see langword="false"/> for blocked addresses, and for private ones unless they are allowed.</returns>
    public bool IsAllowed(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        address = Unwrap(address);
        if (address.Equals(IPAddress.Broadcast) || BlockedRanges.Any(range => InRange(address, range.Network, range.PrefixLength)))
        {
            return false;
        }

        return _options.Value.AllowPrivateNetworks || !IsLocalAddress(address);
    }

    // As IsAllowed, and a private address is also allowed for an endpoint in NetworkOptions.AllowedPrivateEndpoints.
    private bool IsAllowed(IPAddress address, string host, int port) =>
        IsAllowed(address)
        || (IsLocalAddress(address) && !IsAlwaysBlocked(address) && _options.Value.IsAllowedPrivateEndpoint(host, port));

    private static bool IsAlwaysBlocked(IPAddress address)
    {
        address = Unwrap(address);
        return address.Equals(IPAddress.Broadcast) || BlockedRanges.Any(range => InRange(address, range.Network, range.PrefixLength));
    }

    /// <summary>
    /// Returns whether a URL's server is on this computer or the private network, judged from the URL alone:
    /// <c>localhost</c>, a loopback or private IP address, or an endpoint listed in
    /// <see cref="NetworkOptions.AllowedPrivateEndpoints"/>. Any other host name counts as external, since DNS could
    /// point it anywhere.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns><see langword="true"/> when data sent there stays on the user's own computer or network.</returns>
    public bool IsLocalUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.IsLoopback
            || (IPAddress.TryParse(url.IdnHost.Trim('[', ']'), out var address) && IsLocalAddress(address))
            || _options.Value.IsAllowedPrivateEndpoint(url.IdnHost, url.Port);
    }

    /// <summary>Returns whether an address is on this machine or a private network: loopback, private, shared or unique local.</summary>
    /// <param name="address">The address.</param>
    /// <returns><see langword="true"/> for local addresses; data sent there stays on the user's own network.</returns>
    public static bool IsLocalAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var unwrapped = Unwrap(address);
        return PrivateRanges.Any(range => InRange(unwrapped, range.Network, range.PrefixLength));
    }

    /// <summary>
    /// Opens the connection of a guarded request: resolves the host and connects to its first allowed address, so the
    /// address checked is the address used.
    /// </summary>
    /// <param name="context">The connection the handler needs.</param>
    /// <param name="cancellationToken">Cancels the connection.</param>
    /// <returns>The connected stream.</returns>
    /// <exception cref="OutboundRequestBlockedException">Every address of the host is blocked.</exception>
    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var allowed = await ResolveAllowedAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);

        // Try each allowed address in order, as a browser does: "localhost" resolves to ::1 first, and a server such as
        // Ollama may listen on 127.0.0.1 only. Blocked addresses are never tried.
        SocketException? last = null;
        foreach (var address in allowed)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException exception)
            {
                socket.Dispose();
                last = exception;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw last!;
    }

    /// <summary>
    /// Resolves a host and keeps the addresses the guard allows, for a connection that isn't made over HTTP, such as a
    /// SQL Server connection: connect to one of these addresses, so the address checked is the address used.
    /// </summary>
    /// <param name="host">The host name or IP address.</param>
    /// <param name="port">The port, for <see cref="NetworkOptions.AllowedPrivateEndpoints"/>.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The allowed addresses, in the resolver's order; never empty.</returns>
    /// <exception cref="OutboundRequestBlockedException">Every address of the host is blocked, or it has none.</exception>
    public async Task<IReadOnlyList<IPAddress>> ResolveAllowedAsync(string host, int port, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal)
            ? [literal]
            : MetadataHostNames.Contains(host.TrimEnd('.'), StringComparer.OrdinalIgnoreCase) ? [] : await _resolver.ResolveAsync(host, cancellationToken).ConfigureAwait(false);
        var allowed = addresses.Where(address => IsAllowed(address, host, port)).ToList();
        return allowed.Count == 0 ? throw new OutboundRequestBlockedException(BlockedMessage(host)) : allowed;
    }

    /// <summary>Creates the message handler of the guarded <see cref="HttpClient"/>.</summary>
    /// <returns>A handler that connects through <see cref="ConnectAsync"/>, never follows redirects and never uses a proxy.</returns>
    public SocketsHttpHandler CreateHandler() => new()
    {
        ConnectCallback = ConnectAsync,
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    private string BlockedMessage(string host) => _options.Value.AllowPrivateNetworks
        ? $"NeuRail doesn't connect to \"{host}\": cloud metadata and link-local addresses are blocked."
        : $"NeuRail doesn't connect to \"{host}\": this server blocks cloud metadata, link-local, private and local network addresses. An administrator can allow private network addresses.";

    /// <summary>
    /// Returns the IPv4 address an IPv6 address carries (IPv4-mapped, IPv4-compatible <c>::a.b.c.d</c>, NAT64
    /// <c>64:ff9b::/96</c> and 6to4 <c>2002::/16</c>), so the IPv4 rules apply to it; any other address unchanged.
    /// </summary>
    private static IPAddress Unwrap(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        if (InRange(address, Nat64Prefix, 96))
        {
            return new IPAddress(bytes[12..]);
        }

        if (InRange(address, SixToFourPrefix, 16))
        {
            return new IPAddress(bytes[2..6]);
        }

        // IPv4-compatible (deprecated): the first 96 bits are zero. :: and ::1 keep their IPv6 meaning.
        if (bytes.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0 && !address.Equals(IPAddress.IPv6Any) && !address.Equals(IPAddress.IPv6Loopback))
        {
            return new IPAddress(bytes[12..]);
        }

        return address;
    }

    private static bool InRange(IPAddress address, IPAddress network, int prefixLength)
    {
        var bytes = address.GetAddressBytes();
        var networkBytes = network.GetAddressBytes();
        if (bytes.Length != networkBytes.Length)
        {
            return false;
        }

        var whole = prefixLength / 8;
        var rest = prefixLength % 8;
        return bytes.AsSpan(0, whole).SequenceEqual(networkBytes.AsSpan(0, whole))
            && (rest == 0 || bytes[whole] >> (8 - rest) == networkBytes[whole] >> (8 - rest));
    }
}
