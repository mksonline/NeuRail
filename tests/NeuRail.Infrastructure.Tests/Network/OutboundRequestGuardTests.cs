using System.Net;
using System.Net.Sockets;
using NeuRail.Infrastructure.Network;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Network;

/// <summary>The SSRF guard (R1.12). Host names resolve through a fake resolver; nothing leaves the machine.</summary>
public sealed class OutboundRequestGuardTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("169.254.169.254", true, false)]
    [InlineData("169.254.169.254", false, false)]
    [InlineData("fd00:ec2::254", true, false)]
    [InlineData("fe80::1", true, false)]
    [InlineData("0.0.0.0", true, false)]
    [InlineData("::", true, false)]
    [InlineData("224.0.0.1", true, false)]
    [InlineData("ff02::1", true, false)]
    [InlineData("255.255.255.255", true, false)]
    [InlineData("::ffff:169.254.169.254", true, false)]
    [InlineData("64:ff9b::a9fe:a9fe", true, false)]
    [InlineData("127.0.0.1", true, true)]
    [InlineData("127.0.0.1", false, false)]
    [InlineData("::1", false, false)]
    [InlineData("10.1.2.3", true, true)]
    [InlineData("10.1.2.3", false, false)]
    [InlineData("172.16.0.1", false, false)]
    [InlineData("172.31.255.255", false, false)]
    [InlineData("172.32.0.1", false, true)]
    [InlineData("192.168.1.10", false, false)]
    [InlineData("100.64.0.1", false, false)]
    [InlineData("fc00::1", false, false)]
    [InlineData("8.8.8.8", false, true)]
    [InlineData("2001:4860:4860::8888", false, true)]
    [InlineData("::ffff:8.8.8.8", false, true)]
    [InlineData("64:ff9b::808:808", false, true)]
    // Cloud metadata outside link-local: blocked even when private networks are allowed.
    [InlineData("100.100.100.200", true, false)]
    [InlineData("100.100.100.200", false, false)]
    [InlineData("100.100.100.201", true, true)]
    [InlineData("168.63.129.16", true, false)]
    [InlineData("168.63.129.16", false, false)]
    [InlineData("192.0.0.192", true, false)]
    [InlineData("192.0.0.192", false, false)]
    [InlineData("::ffff:100.100.100.200", true, false)]
    // IPv4-compatible addresses carry the IPv4 address.
    [InlineData("::169.254.169.254", true, false)]
    [InlineData("::169.254.169.254", false, false)]
    [InlineData("::a9fe:a9fe", true, false)]
    [InlineData("::10.0.0.1", true, true)]
    [InlineData("::10.0.0.1", false, false)]
    [InlineData("::8.8.8.8", false, true)]
    // 6to4 carries the IPv4 address in bytes 2 to 5.
    [InlineData("2002:a9fe:a9fe::", true, false)]
    [InlineData("2002:a9fe:a9fe::", false, false)]
    [InlineData("2002:6464:64c8::1", true, false)]
    [InlineData("2002:a00:1::", true, true)]
    [InlineData("2002:a00:1::", false, false)]
    [InlineData("2002:808:808::1", false, true)]
    // Site-local and local-use NAT64 are always blocked.
    [InlineData("fec0::1", true, false)]
    [InlineData("fec0::1", false, false)]
    [InlineData("feff::1", true, false)]
    [InlineData("64:ff9b:1::a9fe:a9fe", true, false)]
    [InlineData("64:ff9b:1::808:808", false, false)]
    public void IsAllowed_Address_FollowsTheRules(string address, bool allowPrivateNetworks, bool expected)
    {
        Assert.Equal(expected, Guard(allowPrivateNetworks).IsAllowed(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("https://api.example.com/v1")]
    [InlineData("http://10.0.0.5:8080")]
    public void TryCheckUrl_UsableUrl_Passes(string text)
    {
        Assert.True(Guard().TryCheckUrl(text, out var url, out var problem));
        Assert.Equal(new Uri(text), url);
        Assert.Null(problem);
    }

    [Theory]
    [InlineData(null, "http or https")]
    [InlineData("localhost:11434", "http or https")]
    [InlineData("ftp://example.com", "http or https")]
    [InlineData("/relative", "http or https")]
    [InlineData("http://user:pass@example.com", "user name or password")]
    [InlineData("http://metadata.google.internal/", "metadata")]
    [InlineData("http://169.254.169.254/latest", "metadata")]
    public void TryCheckUrl_UnusableUrl_SaysWhy(string? text, string reason)
    {
        Assert.False(Guard().TryCheckUrl(text, out var url, out var problem));
        Assert.Null(url);
        Assert.Contains(reason, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TryCheckUrl_PrivateAddressWhenNotAllowed_SaysAnAdministratorCanAllowIt()
    {
        Assert.False(Guard(allowPrivateNetworks: false).TryCheckUrl("http://192.168.1.10:11434", out _, out var problem));

        // R4.14: advice names no setting key; the key is in the docs.
        Assert.Contains("An administrator can allow private network addresses.", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("Flowchemy:", problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_HostResolvingToAMetadataAddress_IsBlockedAtConnectTime()
    {
        var guard = Guard(resolver: new FakeHostResolver(new() { ["evil.test"] = [IPAddress.Parse("169.254.169.254")] }));
        using var client = new HttpClient(guard.CreateHandler());

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://evil.test/"), Token));

        Assert.Contains("evil.test", Messages(exception), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_PrivateHostWhenNotAllowed_IsBlockedAtConnectTime()
    {
        var guard = Guard(allowPrivateNetworks: false, resolver: new FakeHostResolver(new() { ["ollama.test"] = [IPAddress.Loopback] }));
        using var client = new HttpClient(guard.CreateHandler());

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://ollama.test:11434/"), Token));

        Assert.Contains("An administrator can allow private network addresses.", Messages(exception), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_AllowedPrivateEndpoint_ConnectsWhenPrivateNetworksAreBlocked()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = AnswerOnceAsync(listener);
        var guard = Guard(
            allowPrivateNetworks: false,
            resolver: new FakeHostResolver(new() { ["host.docker.internal"] = [IPAddress.Parse("169.254.0.1"), IPAddress.Loopback] }),
            allowedPrivateEndpoints: [$"HOST.docker.internal:{port}"]);
        using var client = new HttpClient(guard.CreateHandler());

        var body = await client.GetStringAsync(new Uri($"http://host.docker.internal:{port}/api/tags"), Token);

        Assert.Equal("ok", body);
        await server;
    }

    [Fact]
    public async Task Send_AllowedPrivateEndpointOnAnotherPort_IsBlocked()
    {
        var guard = Guard(
            allowPrivateNetworks: false,
            resolver: new FakeHostResolver(new() { ["host.docker.internal"] = [IPAddress.Loopback] }),
            allowedPrivateEndpoints: ["host.docker.internal:11434"]);
        using var client = new HttpClient(guard.CreateHandler());

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://host.docker.internal:5432/"), Token));

        Assert.Contains("An administrator can allow private network addresses.", Messages(exception), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://192.168.1.10:11434", true)]
    [InlineData("http://192.168.1.10:8080", false)]
    [InlineData("http://169.254.169.254:11434", false)]
    public void TryCheckUrl_AllowedPrivateEndpointLiteral_PassesOnlyOnItsPort(string text, bool expected)
    {
        var guard = Guard(allowPrivateNetworks: false, allowedPrivateEndpoints: ["192.168.1.10:11434", "169.254.169.254:11434"]);

        Assert.Equal(expected, guard.TryCheckUrl(text, out _, out _));
    }

    [Fact]
    public void Options_FromEnvironmentStyleConfiguration_BindTheAllowedEndpoints()
    {
        // The Docker image sets Flowchemy__Network__AllowedPrivateEndpoints__0, which configuration reads as this key.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Flowchemy:Network:AllowPrivateNetworks"] = "false",
                ["Flowchemy:Network:AllowedPrivateEndpoints:0"] = "host.docker.internal:11434",
            })
            .Build();
        var options = new NetworkOptions();

        configuration.GetSection("Flowchemy:Network").Bind(options);

        Assert.False(options.AllowPrivateNetworks);
        Assert.True(options.IsAllowedPrivateEndpoint("host.docker.internal", 11434));
    }

    [Fact]
    public void TryCheckUrl_MetadataHostWithATrailingDot_IsBlocked()
    {
        Assert.False(Guard().TryCheckUrl("http://metadata.google.internal./computeMetadata/v1/", out _, out _));
    }

    [Fact]
    public async Task Send_BlockedAddressLiteral_NeverReachesTheResolver()
    {
        using var client = new HttpClient(Guard(resolver: new FakeHostResolver([])).CreateHandler());

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://169.254.169.254/latest/meta-data"), Token));
    }

    [Fact]
    public async Task Send_AllowedHost_ConnectsToTheCheckedAddress()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = AnswerOnceAsync(listener);
        var guard = Guard(resolver: new FakeHostResolver(new() { ["ollama.test"] = [IPAddress.Parse("169.254.0.1"), IPAddress.Loopback] }));
        using var client = new HttpClient(guard.CreateHandler());

        var body = await client.GetStringAsync(new Uri($"http://ollama.test:{port}/api/tags"), Token);

        Assert.Equal("ok", body);
        await server;
    }

    [Fact]
    public async Task Send_FirstAddressRefuses_TriesTheNextAllowedOne()
    {
        // "localhost" resolves to ::1 first, while Ollama listens on 127.0.0.1 only (found in the M6 demo).
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = AnswerOnceAsync(listener);
        var guard = Guard(resolver: new FakeHostResolver(new() { ["ollama.test"] = [IPAddress.IPv6Loopback, IPAddress.Parse("169.254.0.1"), IPAddress.Loopback] }));
        using var client = new HttpClient(guard.CreateHandler());

        var body = await client.GetStringAsync(new Uri($"http://ollama.test:{port}/api/tags"), Token);

        Assert.Equal("ok", body);
        await server;
    }

    [Fact]
    public async Task Send_EveryAddressRefuses_FailsCleanly()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var guard = Guard(resolver: new FakeHostResolver(new() { ["ollama.test"] = [IPAddress.IPv6Loopback, IPAddress.Loopback] }));
        using var client = new HttpClient(guard.CreateHandler());

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri($"http://ollama.test:{port}/"), Token));
    }

    [Fact]
    public async Task Send_NothingListening_FailsCleanly()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var client = new HttpClient(Guard().CreateHandler());

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri($"http://127.0.0.1:{port}/"), Token));
    }

    [Fact]
    public void CreateHandler_Always_NeverRedirectsOrUsesAProxy()
    {
        using var handler = Guard().CreateHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.False(handler.UseCookies);
        Assert.NotNull(handler.ConnectCallback);
    }

    [Fact]
    public async Task ResolveAllowed_HostWithAMetadataAddress_KeepsOnlyTheAllowedOnes()
    {
        var guard = Guard(resolver: new FakeHostResolver(new() { ["sql.test"] = [IPAddress.Parse("169.254.169.254"), IPAddress.Parse("10.0.0.5")] }));

        var allowed = await guard.ResolveAllowedAsync("sql.test", 1433, Token);

        Assert.Equal([IPAddress.Parse("10.0.0.5")], allowed);
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("metadata.google.internal")]
    public async Task ResolveAllowed_MetadataLiteralOrHostName_IsBlockedWithoutAskingTheResolver(string host)
    {
        var guard = Guard(resolver: new FakeHostResolver([]));

        await Assert.ThrowsAsync<OutboundRequestBlockedException>(() => guard.ResolveAllowedAsync(host, 1433, Token));
    }

    [Fact]
    public async Task ResolveAllowed_PrivateHostWhenPrivateNetworksAreBlocked_Throws()
    {
        var guard = Guard(allowPrivateNetworks: false, resolver: new FakeHostResolver(new() { ["sql.test"] = [IPAddress.Parse("192.168.1.10")] }));

        await Assert.ThrowsAsync<OutboundRequestBlockedException>(() => guard.ResolveAllowedAsync("sql.test", 1433, Token));
    }

    [Fact]
    public async Task Arguments_Null_Throw()
    {
        var guard = Guard();

        Assert.Throws<ArgumentNullException>(() => new OutboundRequestGuard(null!, new FakeHostResolver([])));
        Assert.Throws<ArgumentNullException>(() => new OutboundRequestGuard(Options.Create(new NetworkOptions()), null!));
        Assert.Throws<ArgumentNullException>(() => guard.IsAllowed(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => guard.ConnectAsync(null!, Token).AsTask());
    }

    private static OutboundRequestGuard Guard(
        bool allowPrivateNetworks = true, IHostResolver? resolver = null, IEnumerable<string>? allowedPrivateEndpoints = null)
    {
        var options = new NetworkOptions { AllowPrivateNetworks = allowPrivateNetworks };
        foreach (var endpoint in allowedPrivateEndpoints ?? [])
        {
            options.AllowedPrivateEndpoints.Add(endpoint);
        }

        return new(Options.Create(options), resolver ?? new FakeHostResolver([]));
    }

    private static string Messages(Exception exception)
    {
        var messages = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }

        return string.Join(" | ", messages);
    }

    private static async Task AnswerOnceAsync(TcpListener listener)
    {
        using var connection = await listener.AcceptTcpClientAsync(Token);
        await using var stream = connection.GetStream();
        var buffer = new byte[4096];
        _ = await stream.ReadAsync(buffer, Token);
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray(), Token);
    }
}
