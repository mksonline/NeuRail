using System.Net;
using NeuRail.Core.Services;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Network;
using NeuRail.Infrastructure.Storage;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests;

public sealed class InfrastructureServiceCollectionExtensionsTests : IDisposable
{
    private readonly TempDirectory _data = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InitializeNeuRailStorageAsync_EmptyDataDirectory_CreatesTheDatabaseAndFolders()
    {
        await using var provider = Services().BuildServiceProvider();

        await provider.InitializeNeuRailStorageAsync(Token);

        Assert.True(File.Exists(Path.Join(_data.Path, "flowchemy.db")));
        Assert.True(Directory.Exists(Path.Join(_data.Path, "files")));
        await using var scope = provider.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().Database.GetPendingMigrationsAsync(Token));
    }

    [Fact]
    public async Task AddNeuRailInfrastructure_Always_RegistersEveryService()
    {
        await using var provider = Services().BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;

        Assert.Null(services.GetRequiredService<IWorkspaceContext>().WorkspaceId);
        Assert.Same(services.GetRequiredService<WorkspaceFileStore>(), services.GetRequiredService<IFileStore>());
        Assert.NotNull(services.GetRequiredService<AuditLog>());
        Assert.NotNull(services.GetRequiredService<CredentialVault>());
        Assert.NotNull(services.GetRequiredService<NeuRail.Infrastructure.Vaults.ApiKeyVault>());
        Assert.NotNull(services.GetRequiredService<CredentialService>());
        Assert.Equal(5, services.GetRequiredService<CredentialKindRegistry>().Kinds.Count);
        Assert.IsType<NeuRail.Infrastructure.Tools.ToolCatalog>(services.GetRequiredService<NeuRail.Core.Services.IToolCatalog>());
        Assert.IsType<NeuRail.Infrastructure.Tables.DataTableSource>(services.GetRequiredService<NeuRail.Core.Services.IDataTableSource>());
        Assert.Equal(
            [NeuRail.Core.Ontology.SqliteQueryDialect.DialectId, NeuRail.Infrastructure.Tables.SqlServerQueryDialect.DialectId],
            services.GetServices<NeuRail.Core.Ontology.IQueryDialect>().Select(dialect => dialect.Id));
        Assert.Same(services.GetRequiredService<CredentialChatClientProvider>(), services.GetRequiredService<IChatClientProvider>());
        Assert.NotNull(services.GetRequiredService<OutboundRequestGuard>());
        Assert.NotNull(services.GetRequiredService<IHttpClientFactory>().CreateClient(OutboundRequestGuard.HttpClientName));
        Assert.Same(TimeProvider.System, services.GetRequiredService<TimeProvider>());
    }

    [Fact]
    public async Task HostResolver_Localhost_ResolvesWithoutTheNetwork()
    {
        await using var provider = Services().BuildServiceProvider();

        var addresses = await provider.GetRequiredService<IHostResolver>().ResolveAsync("localhost", Token);

        Assert.Contains(addresses, IPAddress.IsLoopback);
    }

    [Fact]
    public void AddNeuRailInfrastructure_NullServices_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => InfrastructureServiceCollectionExtensions.AddNeuRailInfrastructure(null!));
    }

    [Fact]
    public async Task InitializeNeuRailStorageAsync_NullServices_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => InfrastructureServiceCollectionExtensions.InitializeNeuRailStorageAsync(null!, Token));
    }

    public void Dispose() => _data.Dispose();

    private ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddNeuRailInfrastructure();
        services.Configure<StorageOptions>(options => options.DataDirectory = _data.Path);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddLogging();
        return services;
    }
}
