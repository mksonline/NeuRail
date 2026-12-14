using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using NeuRail.Web.Hosting;

namespace NeuRail.Web.Tests.Hosting;

/// <summary>
/// The certificate of a server run outside <c>dotnet run</c>, such as the Docker container (Q9, DEC-063): created
/// self-signed on first start, reused after, renewed only when NeuRail made it and it is about to expire, and a
/// supplied certificate is used as it is.
/// </summary>
public sealed class HttpsCertificateTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private readonly string folder = Path.Join(Path.GetTempPath(), "neurail-cert-" + Guid.NewGuid().ToString("N"));

    private string CertificatePath => Path.Join(folder, "https", "neurail.pfx");

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void LoadOrCreate_NoFile_CreatesASelfSignedLocalhostCertificate()
    {
        using var certificate = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(Now));

        Assert.True(File.Exists(CertificatePath));
        Assert.True(certificate.HasPrivateKey);
        Assert.Equal(certificate.Subject, certificate.Issuer);
        Assert.Contains("CN=localhost", certificate.Subject, StringComparison.Ordinal);
        Assert.Equal(Now.Add(HttpsCertificate.Lifetime).UtcDateTime, certificate.NotAfter.ToUniversalTime(), TimeSpan.FromSeconds(1));
        var names = Assert.Single(certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>());
        Assert.Contains("localhost", names.EnumerateDnsNames());
        Assert.Contains(System.Net.IPAddress.Loopback, names.EnumerateIPAddresses());
    }

    [Fact]
    public void LoadOrCreate_NoFile_OnlyTheServerAccountCanReadTheKey()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes only.");
        using var certificate = HttpsCertificate.LoadOrCreate(CertificatePath, null, new FixedTime(Now));
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CertificatePath));
    }

    [Fact]
    public void LoadOrCreate_SecondStart_ReusesTheCertificate()
    {
        using var first = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(Now));

        using var second = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(Now.AddDays(100)));

        Assert.Equal(first.Thumbprint, second.Thumbprint);
    }

    [Fact]
    public void LoadOrCreate_OwnCertificateAboutToExpire_IsReplaced()
    {
        using var first = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(Now));
        var late = first.NotAfter.ToUniversalTime().AddDays(-1);

        using var second = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(late));

        Assert.NotEqual(first.Thumbprint, second.Thumbprint);
        Assert.True(second.NotAfter > first.NotAfter);
    }

    [Fact]
    public void LoadOrCreate_Renewed_LeavesOnlyTheNewFileWithTheServersMode()
    {
        using var first = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(Now));
        var late = first.NotAfter.ToUniversalTime().AddDays(-1);

        using var second = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(late));

        // Written to a temporary file and moved over the old one, so no half-written or temporary file is left.
        Assert.Equal([CertificatePath], Directory.GetFiles(Path.GetDirectoryName(CertificatePath)!));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CertificatePath));
        }
    }

    [Fact]
    public void LoadOrCreate_SuppliedCertificate_IsUsedEvenNearExpiry()
    {
        using (var key = System.Security.Cryptography.ECDsa.Create())
        {
            var request = new CertificateRequest("CN=neurail.example, O=Example", key, System.Security.Cryptography.HashAlgorithmName.SHA256);
            using var supplied = request.CreateSelfSigned(Now.AddDays(-10), Now.AddDays(2));
            Directory.CreateDirectory(Path.GetDirectoryName(CertificatePath)!);
            File.WriteAllBytes(CertificatePath, supplied.Export(X509ContentType.Pkcs12, "pw"));
        }

        using var certificate = HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(Now));

        Assert.Contains("CN=neurail.example", certificate.Subject, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadOrCreate_WrongPassword_Throws()
    {
        using (HttpsCertificate.LoadOrCreate(CertificatePath, "pw", new FixedTime(Now)))
        {
        }

        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => HttpsCertificate.LoadOrCreate(CertificatePath, "wrong", new FixedTime(Now)));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("https/neurail.pfx", "https/neurail.pfx")]
    public void ResolvePath_RelativeToTheDataDirectory(string? configured, string? expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [HttpsCertificate.PathKey] = configured }).Build();

        var path = HttpsCertificate.ResolvePath(configuration, folder);

        Assert.Equal(expected is null ? null : Path.GetFullPath(Path.Join(folder, expected)), path);
    }

    [Fact]
    public void ResolvePath_Rooted_IsKept()
    {
        var rooted = Path.GetFullPath(Path.Join(folder, "elsewhere", "cert.pfx"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [HttpsCertificate.PathKey] = rooted }).Build();

        Assert.Equal(rooted, HttpsCertificate.ResolvePath(configuration, Path.Join(folder, "data")));
    }

    [Fact]
    public void Trusts_SystemTrusted_IsTrusted() =>
        Assert.True(HealthCheck.Trusts(null, SslPolicyErrors.None, expected: null));

    [Fact]
    public void Trusts_UntrustedAndNoConfiguredCertificate_IsRejected()
    {
        using var certificate = HttpsCertificate.CreateSelfSigned(Now);

        Assert.False(HealthCheck.Trusts(certificate, SslPolicyErrors.RemoteCertificateChainErrors, expected: null));
    }

    [Fact]
    public void Trusts_TheConfiguredSelfSignedCertificate_IsTrusted()
    {
        using var certificate = HttpsCertificate.CreateSelfSigned(Now);

        Assert.True(HealthCheck.Trusts(certificate, SslPolicyErrors.RemoteCertificateChainErrors, certificate.Thumbprint.ToLowerInvariant()));
    }

    [Fact]
    public void Trusts_AnotherCertificate_IsRejected()
    {
        using var configured = HttpsCertificate.CreateSelfSigned(Now);
        using var other = HttpsCertificate.CreateSelfSigned(Now);

        Assert.False(HealthCheck.Trusts(other, SslPolicyErrors.RemoteCertificateChainErrors, configured.Thumbprint));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
