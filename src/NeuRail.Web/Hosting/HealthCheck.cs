using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace NeuRail.Web.Hosting;

/// <summary>
/// <c>NeuRail.Web --health-check</c>: asks the running server for <c>/healthz</c> over HTTPS and exits with 0 when it
/// answers "ok", 1 otherwise. The container's health check runs it, so the image needs no curl (DEC-063). The server's
/// certificate is trusted when the system trusts it, or when it is the very certificate configured in
/// <see cref="HttpsCertificate.PathKey"/>, which is how a self-signed certificate is recognised.
/// </summary>
internal static class HealthCheck
{
    /// <summary>The command-line switch that runs the check instead of the server.</summary>
    public const string Switch = "--health-check";

    /// <summary>How long the check waits for an answer.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Runs the check.</summary>
    /// <param name="args">The command line; an absolute URL after <see cref="Switch"/> replaces the default address.</param>
    /// <param name="output">Where the result is written.</param>
    /// <returns>The process exit code: 0 when the server is healthy.</returns>
    public static async Task<int> RunAsync(string[] args, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .AddEnvironmentVariables("ASPNETCORE_")
            .AddCommandLine([.. args.Where(arg => arg != Switch && !Uri.IsWellFormedUriString(arg, UriKind.Absolute))])
            .Build();
        var url = args.FirstOrDefault(arg => Uri.IsWellFormedUriString(arg, UriKind.Absolute)) ?? DefaultUrl(configuration);
        var dataDirectory = Path.GetFullPath(configuration["Flowchemy:DataDirectory"] ?? "App_Data", Directory.GetCurrentDirectory());
        var expected = ExpectedThumbprint(configuration, dataDirectory);

        using var handler = new SocketsHttpHandler
        {
            SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, certificate, _, errors) => Trusts(certificate, errors, expected) },
        };
        using var client = new HttpClient(handler) { Timeout = Timeout };
        try
        {
            using var response = await client.GetAsync(new Uri(url), CancellationToken.None);
            var body = await response.Content.ReadAsStringAsync(CancellationToken.None);
            var healthy = response.IsSuccessStatusCode && body == "ok";
            await output.WriteLineAsync(healthy ? $"healthy: {url}" : $"unhealthy: {url} answered {(int)response.StatusCode}");
            return healthy ? 0 : 1;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
        {
            await output.WriteLineAsync($"unhealthy: {url}: {exception.Message}");
            return 1;
        }
    }

    /// <summary>Decides whether the server's certificate is trusted.</summary>
    /// <param name="certificate">The certificate the server sent.</param>
    /// <param name="errors">What the system's validation found.</param>
    /// <param name="expected">The thumbprint of the configured certificate, if any.</param>
    /// <returns><see langword="true"/> when the system trusts it, or it is the configured certificate.</returns>
    internal static bool Trusts(X509Certificate? certificate, SslPolicyErrors errors, string? expected) =>
        errors == SslPolicyErrors.None
        || (expected is not null && certificate is not null
            && string.Equals(certificate.GetCertHashString(), expected, StringComparison.OrdinalIgnoreCase));

    private static string DefaultUrl(IConfiguration configuration)
    {
        var port = (configuration["HTTPS_PORTS"] ?? "443").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        return $"https://localhost:{port}/healthz";
    }

    private static string? ExpectedThumbprint(IConfiguration configuration, string dataDirectory)
    {
        if (HttpsCertificate.ResolvePath(configuration, dataDirectory) is not { } path || !File.Exists(path))
        {
            return null;
        }

        using var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, configuration[HttpsCertificate.PasswordKey]);
        return certificate.Thumbprint;
    }
}
