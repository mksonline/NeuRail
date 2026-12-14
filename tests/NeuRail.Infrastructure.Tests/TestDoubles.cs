using System.Net;
using NeuRail.Infrastructure.Network;

namespace NeuRail.Infrastructure.Tests;

/// <summary>A temporary data directory, deleted with the test.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Join(System.IO.Path.GetTempPath(), "neurail-tests", Guid.NewGuid().ToString("N"));

    public TempDirectory() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A file still open on Windows; the temp folder is cleaned up eventually.
        }
    }
}

/// <summary>A clock stopped at one moment.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public static FixedTimeProvider Default { get; } = new(new DateTimeOffset(2026, 11, 22, 10, 30, 0, TimeSpan.Zero));

    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>Resolves host names from a table, so guard tests never use the network.</summary>
internal sealed class FakeHostResolver(Dictionary<string, IPAddress[]> hosts) : IHostResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Task.FromResult(hosts.TryGetValue(host, out var addresses) ? addresses : []);
}
