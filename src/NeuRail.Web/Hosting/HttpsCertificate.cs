using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NeuRail.Web.Hosting;

/// <summary>
/// The HTTPS certificate of a server that isn't run with <c>dotnet run</c>, such as the Docker container (Q9, DEC-063).
/// <c>Flowchemy:Https:CertificatePath</c> names a PKCS#12 file, relative to the data directory unless rooted, and
/// <c>Flowchemy:Https:CertificatePassword</c> its password, if it has one. A supplied file is used as it is. When the
/// file doesn't exist, NeuRail creates a self-signed certificate for <c>localhost</c> there on first start, and
/// replaces it when it is about to expire. Without a path, Kestrel uses its own default (the .NET development
/// certificate under <c>dotnet run</c>).
/// </summary>
internal static class HttpsCertificate
{
    /// <summary>The configuration key of the certificate file.</summary>
    public const string PathKey = "Flowchemy:Https:CertificatePath";

    /// <summary>The configuration key of the certificate file's password.</summary>
    public const string PasswordKey = "Flowchemy:Https:CertificatePassword";

    /// <summary>The organization in the subject of a certificate NeuRail made, so it only ever replaces its own.</summary>
    internal const string SelfSignedOrganization = "NeuRail self-signed";

    /// <summary>How long a self-signed certificate is valid.</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromDays(825);

    /// <summary>How long before expiry a self-signed certificate is replaced.</summary>
    internal static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    /// <summary>Finds the configured certificate file.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="dataDirectory">The data directory, the base of a relative path.</param>
    /// <returns>The full path, or <see langword="null"/> when none is configured.</returns>
    public static string? ResolvePath(IConfiguration configuration, string dataDirectory) =>
        configuration[PathKey] is { Length: > 0 } path ? Path.GetFullPath(Path.Combine(dataDirectory, path)) : null;

    /// <summary>Loads the certificate at <paramref name="path"/>, creating a self-signed one there first if needed.</summary>
    /// <param name="path">The PKCS#12 file.</param>
    /// <param name="password">Its password, or <see langword="null"/>.</param>
    /// <param name="time">The clock.</param>
    /// <returns>The certificate, with its private key.</returns>
    public static X509Certificate2 LoadOrCreate(string path, string? password, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(time);
        if (File.Exists(path))
        {
            var existing = X509CertificateLoader.LoadPkcs12FromFile(path, password);
            if (!IsOwnAndExpiring(existing, time.GetUtcNow()))
            {
                return existing;
            }

            existing.Dispose();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var created = CreateSelfSigned(time.GetUtcNow()))
        {
            // Write a new file, then move it over the old one in one step, so a crash or a full disk never leaves a
            // half-written certificate that stops the next start.
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                // The file holds the private key: only the server's own account may read it.
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            try
            {
                using (var file = new FileStream(temporary, options))
                {
                    file.Write(created.Export(X509ContentType.Pkcs12, password));
                    file.Flush(flushToDisk: true);
                }

                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        return X509CertificateLoader.LoadPkcs12FromFile(path, password);
    }

    /// <summary>Creates a self-signed server certificate for <c>localhost</c>, <c>127.0.0.1</c> and <c>::1</c>.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>The certificate, with its private key.</returns>
    internal static X509Certificate2 CreateSelfSigned(DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=localhost, O={SelfSignedOrganization}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        names.AddIpAddress(IPAddress.IPv6Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1", "Server Authentication")], false));
        return request.CreateSelfSigned(now.AddDays(-1), now.Add(Lifetime));
    }

    private static bool IsOwnAndExpiring(X509Certificate2 certificate, DateTimeOffset now) =>
        certificate.Subject.Contains($"O={SelfSignedOrganization}", StringComparison.Ordinal)
        && certificate.NotAfter.ToUniversalTime() - now.UtcDateTime < RenewBefore;
}
