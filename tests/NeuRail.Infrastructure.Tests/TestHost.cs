using System.Text.Json;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Vaults;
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

    /// <summary>
    /// Adds an assistant as a save leaves it (DEC-171): a provider, its settings and, with a secret, a credential of
    /// the vault that the assistant names, bound to the host of its address unless the test says otherwise.
    /// </summary>
    /// <param name="name">The assistant's name.</param>
    /// <param name="provider">Its provider's kind id.</param>
    /// <param name="settings">Its settings as JSON, such as the base URL.</param>
    /// <param name="secret">The secret of its credential, or none.</param>
    /// <param name="hosts">The credential's hosts; by default the host of the assistant's address.</param>
    /// <param name="models">The models it lists.</param>
    /// <returns>The assistant's row.</returns>
    public async Task<Assistant> AddAssistantAsync(string name, string provider, string settings = "{}", string? secret = null, string? hosts = null, params string[] models)
    {
        await using var scope = CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var now = Time.GetUtcNow().UtcDateTime;
        var row = new Assistant
        {
            Id = Guid.NewGuid(),
            Name = name,
            Provider = provider,
            Settings = settings,
            Models = models.Length == 0 ? null : JsonSerializer.Serialize(models),
            Model = models.FirstOrDefault() ?? string.Empty,
            CreatedAt = now,
            UpdatedAt = now,
        };
        if (secret is not null)
        {
            var kind = scope.ServiceProvider.GetRequiredService<CredentialKindRegistry>().Find(provider);
            row.CredentialName = VaultMove.KeyName(name);
            db.ApiKeys.Add(new ApiKey
            {
                Id = Guid.NewGuid(),
                Name = row.CredentialName,
                ProtectedValue = scope.ServiceProvider.GetRequiredService<ApiKeyVault>().Protect(secret),
                Hosts = hosts ?? kind?.HostOf(new CredentialValues(ModelConnections.ReadSettings(row), new Dictionary<string, string>())),
                CreatedAt = now,
                UpdatedAt = now,
                ValueSetAt = now,
            });
        }

        db.Assistants.Add(row);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return row;
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }
}
