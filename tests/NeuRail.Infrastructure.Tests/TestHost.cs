using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace NeuRail.Infrastructure.Tests;

/// <summary>
/// The infrastructure as a host wires it: a SQLite file in a temporary data directory, an ephemeral key ring, a fake
/// clock, and one workspace that every scope works in.
/// </summary>
internal sealed class TestHost : IAsyncDisposable
{
    private readonly TempDirectory _data = new();

    private TestHost(Action<IServiceCollection>? configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNeuRailInfrastructure();
        services.Configure<StorageOptions>(options => options.DataDirectory = _data.Path);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton<TimeProvider>(Time);
        services.AddScoped<IWorkspaceContext>(_ => new FixedWorkspaceContext(WorkspaceId));
        configure?.Invoke(services);
        Services = services.BuildServiceProvider(validateScopes: true);
    }

    public Guid WorkspaceId { get; } = Guid.NewGuid();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 11, 22, 10, 30, 0, TimeSpan.Zero));

    public ServiceProvider Services { get; }

    public static async Task<TestHost> StartAsync(Action<IServiceCollection>? configure = null)
    {
        var host = new TestHost(configure);
        await host.Services.InitializeNeuRailStorageAsync(TestContext.Current.CancellationToken);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Workspaces.Add(new Workspace { Id = host.WorkspaceId, Name = "Test", CreatedAt = host.Time.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return host;
    }

    public AsyncServiceScope CreateScope() => Services.CreateAsyncScope();

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }
}
