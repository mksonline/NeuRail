using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NeuRail.Web.Hosting;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>
/// <c>--health-check</c>, the container's probe (DEC-063): it trusts the configured self-signed certificate, reports
/// healthy only on "ok", and fails, rather than hangs, when nothing answers. The server is a loopback Kestrel.
/// </summary>
public sealed class HealthCheckTests : IDisposable
{
    private readonly string folder = Path.Join(Path.GetTempPath(), "neurail-health-" + Guid.NewGuid().ToString("N"));

    private string CertificatePath => Path.Join(folder, "neurail.pfx");

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_ServerWithTheConfiguredCertificate_ReturnsZero()
    {
        await using var server = await StartAsync("ok", 200);
        var output = new StringWriter();

        var code = await HealthCheck.RunAsync([HealthCheck.Switch, server.Url, $"--{HttpsCertificate.PathKey}={CertificatePath}", $"--{HttpsCertificate.PasswordKey}=pw"], output);

        Assert.Equal(0, code);
        Assert.StartsWith("healthy: ", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_SelfSignedCertificateNotConfigured_ReturnsOne()
    {
        await using var server = await StartAsync("ok", 200);
        var output = new StringWriter();

        var code = await HealthCheck.RunAsync([HealthCheck.Switch, server.Url], output);

        Assert.Equal(1, code);
        Assert.StartsWith("unhealthy: ", output.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("starting", 200)]
    [InlineData("ok", 503)]
    public async Task RunAsync_ServerNotHealthy_ReturnsOne(string body, int status)
    {
        await using var server = await StartAsync(body, status);
        var output = new StringWriter();

        var code = await HealthCheck.RunAsync([HealthCheck.Switch, server.Url, $"--{HttpsCertificate.PathKey}={CertificatePath}", $"--{HttpsCertificate.PasswordKey}=pw"], output);

        Assert.Equal(1, code);
        Assert.StartsWith("unhealthy: ", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_NoUrl_AsksLocalhostOnTheHttpsPort()
    {
        await using var server = await StartAsync("ok", 200);
        var output = new StringWriter();

        var code = await HealthCheck.RunAsync([HealthCheck.Switch, $"--HTTPS_PORTS={server.Port};9999", $"--{HttpsCertificate.PathKey}={CertificatePath}", $"--{HttpsCertificate.PasswordKey}=pw"], output);

        Assert.Equal(0, code);
        Assert.Equal($"healthy: https://localhost:{server.Port}/healthz", output.ToString().Trim());
    }

    [Fact]
    public async Task RunAsync_ConfiguredCertificateFileMissing_TrustsOnlyTheSystem()
    {
        await using var server = await StartAsync("ok", 200);
        var output = new StringWriter();

        var code = await HealthCheck.RunAsync([HealthCheck.Switch, server.Url, $"--{HttpsCertificate.PathKey}={Path.Join(folder, "missing.pfx")}"], output);

        Assert.Equal(1, code);
        Assert.StartsWith("unhealthy: ", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_NothingListening_ReturnsOne()
    {
        string url;
        await using (var server = await StartAsync("ok", 200))
        {
            url = server.Url;
        }

        var output = new StringWriter();

        var code = await HealthCheck.RunAsync([HealthCheck.Switch, url], output);

        Assert.Equal(1, code);
        Assert.StartsWith("unhealthy: ", output.ToString(), StringComparison.Ordinal);
    }

    private async Task<Server> StartAsync(string body, int status)
    {
        var certificate = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", TimeProvider.System);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(kestrel => kestrel.Listen(System.Net.IPAddress.IPv6Any, 0, listen => listen.UseHttps(certificate)));
        var app = builder.Build();
        app.MapGet("/healthz", () => Results.Text(body, statusCode: status));
        await app.StartAsync(TestContext.Current.CancellationToken);
        // Any address, IPv4 and IPv6, so "localhost" reaches it whichever it resolves to first.
        var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single().Replace("[::]", "localhost", StringComparison.Ordinal)).Port;
        return new Server(app, certificate, $"https://localhost:{port}/healthz", port);
    }

    private sealed record Server(WebApplication App, System.Security.Cryptography.X509Certificates.X509Certificate2 Certificate, string Url, int Port) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
            Certificate.Dispose();
        }
    }
}
