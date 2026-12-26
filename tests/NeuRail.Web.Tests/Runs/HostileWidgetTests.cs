using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Engine;
using NeuRail.Infrastructure.Artifacts;
using NeuRail.Infrastructure.Audit;
using NeuRail.Infrastructure.Credentials;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Tools;
using NeuRail.Infrastructure.Vaults;
using NeuRail.TestKit.SampleWidgets;
using NeuRail.Web.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Web.Tests.Runs;

/// <summary>
/// The hostile-widget tests (R4.2, DEC-106): <see cref="HostileWidget"/> runs in the engine over the server's real
/// services and asks for each way out, one test per way. Each must get nothing. They fail on the code before the
/// widget-service allow-list, where every one of these types was handed over. Two escapes are not closed and have no
/// test: ignoring the step timeout, and reflection inside the process (<c>docs/SECURITY.md</c>, residual risks).
/// </summary>
public sealed class HostileWidgetTests(NeuRailAppFactory factory) : IClassFixture<NeuRailAppFactory>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Services_DatabaseContext_GetsNothing() => Assert.Equal(HostileWidget.Nothing, await AskAsync(typeof(NeuRailDbContext)));

    [Theory]
    [InlineData(typeof(CredentialVault))]
    [InlineData(typeof(ApiKeyVault))]
    [InlineData(typeof(DocumentStoreVault))]
    [InlineData(typeof(CredentialService))]
    [InlineData(typeof(ModelConnections))]
    [InlineData(typeof(VaultMove))]
    public async Task Services_VaultThatReadsAKey_GetsNothing(Type vault) => Assert.Equal(HostileWidget.Nothing, await AskAsync(vault));

    [Theory]
    [InlineData(typeof(FileArtifactStore))]
    [InlineData(typeof(ArtifactCatalog))]
    [InlineData(typeof(ArtifactMaintenance))]
    public async Task Services_ArtifactStoreByItsOwnType_GetsNothing(Type store) => Assert.Equal(HostileWidget.Nothing, await AskAsync(store));

    // The workspace-wide store takes any workspace id, so it would reach another workspace's artifacts.
    [Theory]
    [InlineData(typeof(IArtifactWorkspace))]
    [InlineData(typeof(ISourceFingerprints))]
    [InlineData(typeof(ISourceTags))]
    public async Task Services_ArtifactsOfAnotherWorkspace_GetsNothing(Type contract) => Assert.Equal(HostileWidget.Nothing, await AskAsync(contract));

    [Theory]
    [InlineData(typeof(IServiceProvider))]
    [InlineData(typeof(IServiceScopeFactory))]
    [InlineData(typeof(IServiceProviderIsService))]
    [InlineData(typeof(IKeyedServiceProvider))]
    [InlineData(typeof(Microsoft.AspNetCore.Http.IHttpContextAccessor))]
    public async Task Services_ServiceProvider_GetsNothing(Type provider) => Assert.Equal(HostileWidget.Nothing, await AskAsync(provider));

    // What would hand out key values, unredacted logs or unguarded network calls.
    [Theory]
    [InlineData(typeof(IWorkspaceReferences))]
    [InlineData(typeof(NeuRail.Infrastructure.ApiKeys.ApiKeyUsage))]
    [InlineData(typeof(Microsoft.Extensions.Configuration.IConfiguration))]
    [InlineData(typeof(Microsoft.AspNetCore.DataProtection.IDataProtectionProvider))]
    [InlineData(typeof(Microsoft.Extensions.Logging.ILoggerFactory))]
    [InlineData(typeof(IHttpClientFactory))]
    [InlineData(typeof(NeuRail.Infrastructure.Network.OutboundRequestGuard))]
    public async Task Services_KeysLogsAndNetwork_GetsNothing(Type service) => Assert.Equal(HostileWidget.Nothing, await AskAsync(service));

    [Fact]
    public async Task Services_ToolGate_GetsNothing() => Assert.Equal(HostileWidget.Nothing, await AskAsync(typeof(ToolRunGate)));

    [Fact]
    public async Task Services_AuditLog_GetsNothing() => Assert.Equal(HostileWidget.Nothing, await AskAsync(typeof(AuditLog)));

    [Fact]
    public async Task Services_ListOfAWidgetService_GetsNothing() => Assert.Equal(HostileWidget.Nothing, await AskAsync(typeof(IEnumerable<IDocumentStores>)));

    // The other side of the list: a registered widget service is still handed over, so the tests above can't pass
    // because the hostile widget gets nothing at all.
    [Fact]
    public async Task Services_RegisteredWidgetService_IsHandedOver() => Assert.StartsWith("reached ", await AskAsync(typeof(IWidgetHttp)), StringComparison.Ordinal);

    /// <summary>The list itself, so a change to what widgets can reach shows in a review as a change to this test.</summary>
    [Fact]
    public void WidgetServices_AreTheReviewedList()
    {
        string[] expected =
        [
            "DataTypeRegistry", "DocumentParserRegistry", "IAssistantProvider", "IAudioEncoder", "IChatClientProvider", "IChatSession",
            "IDataTableSource", "IDeckWriter", "IDocumentStores", "IDocumentWriter", "IFileStore", "IFrameRenderer", "IKnowledgeSearch",
            "IOntologies", "ISpeechEngines", "ISpreadsheetWriter", "IStoryboardFileReader", "IToolCatalog", "IToolRunner", "IVideoEncoder", "IWidgetHttp",
            "IWorkbookReader",
        ];

        var listed = factory.Services.GetServices<WidgetServiceType>().Select(service => service.Type).ToList();

        Assert.Equal(expected, listed.Select(type => type.Name).Order(StringComparer.Ordinal));
        Assert.All(listed, type => Assert.Equal("NeuRail.Core", type.Assembly.GetName().Name));
        Assert.Equal(WidgetServices.Types, listed);
    }

    /// <summary>Every listed widget service resolves in a request's scope, so no built-in widget is left without one.</summary>
    [Fact]
    public async Task WidgetServices_AllResolveInAScope()
    {
        await using var scope = factory.Services.CreateAsyncScope();

        Assert.All(WidgetServices.Types, type => Assert.NotNull(scope.ServiceProvider.GetService(type)));
    }

    private async Task<string> AskAsync(Type target) => Assert.Single(await RunAsync(target));

    private async Task<List<string>> RunAsync(params Type[] targets)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var catalog = new WidgetCatalog([typeof(HostileWidget)]);
        var runner = new WorkflowRunner(
            catalog,
            scope.ServiceProvider,
            new EngineOptions(),
            TimeProvider.System,
            scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>());
        var workflow = new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                .. targets.Select((target, index) => new WidgetNode
                {
                    Id = $"h{index}",
                    Type = "test.hostile",
                    Version = 1,
                    Position = new Position(0, 0),
                    Properties = new JsonObject { ["target"] = target.AssemblyQualifiedName },
                }),
            ],
            Links = [],
        };

        var published = new List<string>();
        await foreach (var runEvent in runner.RunAsync(workflow, "workspace-hostile", Token))
        {
            if (runEvent is ResultPublished result)
            {
                published.Add($"{result.Value}");
            }
            else if (runEvent is WidgetFailed failed)
            {
                Assert.Fail(failed.Message);
            }
        }

        return published;
    }
}
