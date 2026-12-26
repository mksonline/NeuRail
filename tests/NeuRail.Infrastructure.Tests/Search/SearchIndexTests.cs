using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Search;

/// <summary>
/// Store search indexes (R2.1, R2.8, Q3): Build reads only changed files and drops removed ones, search finds the
/// closest passages in the workspace's stores, and Confidential stores only use local embedding models.
/// </summary>
public sealed class SearchIndexTests : IAsyncLifetime
{
    private TestHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(services => services
            .AddSingleton<IDocumentParser, PlainTextDocumentParser>()
            .AddSingleton<DocumentParserRegistry>());
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Assistants.Add(new Assistant { Id = Guid.NewGuid(), Name = "Echo", Provider = "echo", Model = "hash" });
        db.Assistants.Add(new Assistant { Id = Guid.NewGuid(), Name = "Hosted", Provider = "openai-compatible", Settings = "{\"baseUrl\":\"https://api.example.com/v1\"}", Model = "m" });
        db.DocumentStores.Add(new DocumentStore
        {
            Id = Guid.NewGuid(),
            Name = "Contracts",
            Kind = DocumentStoreKind.Uploaded,
            CanAdd = true,
            IncludeSubfolders = true,
            IndexCredential = "Echo",
            IndexModel = "hash",
        });
        await db.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Build_ThenSearch_FindsTheClosestPassageWithItsFile()
    {
        await AddAsync("acme.md", "# Acme\n\nThe Acme contract ends in 2027 and is worth 10,000 dollars.");
        await AddAsync("globex.md", "# Globex\n\nThe Globex agreement covers cleaning services in Toronto.");

        var result = await BuildAsync();
        var passages = await SearchAsync([new Knowledge("Contracts", string.Empty, [])], "When does the Acme contract end?");

        Assert.Equal((2, 2, 0, 0, 2), (result.Files, result.Indexed, result.Unchanged, result.Removed, result.IndexedFiles));
        Assert.Empty(result.Problems);
        Assert.Equal("acme.md", passages[0].Path);
        Assert.Equal("Contracts", passages[0].Store);
        Assert.Contains("2027", passages[0].Text, StringComparison.Ordinal);
        Assert.True(passages[0].Score > passages[1].Score);
    }

    [Fact]
    public async Task Build_Again_SkipsUnchangedFilesAndRemovesDeletedOnes()
    {
        await AddAsync("acme.md", "Acme ends in 2027.");
        await AddAsync("globex.md", "Globex ends in 2028.");
        await BuildAsync();
        await using (var scope = _host.CreateScope())
        {
            var store = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().DocumentStores.SingleAsync(Ct);
            scope.ServiceProvider.GetRequiredService<FolderStoreProvider>().DeleteUpload(store, "globex.md");
        }

        await AddAsync("initech.md", "Initech ends in 2029.");
        var result = await BuildAsync();

        Assert.Equal((2, 1, 1, 1, 2), (result.Files, result.Indexed, result.Unchanged, result.Removed, result.IndexedFiles));
    }

    [Fact]
    public async Task Search_FolderAndTypes_OnlyCoverTheirFiles()
    {
        await AddAsync("2026/acme.md", "Acme ends in 2027.");
        await AddAsync("2025/globex.md", "Globex ends in 2027.");
        await BuildAsync();

        var passages = await SearchAsync([new Knowledge("$store:Contracts", "2026", [".md"])], "ends in 2027");

        Assert.Equal(["2026/acme.md"], passages.Select(passage => passage.Path));
    }

    [Fact]
    public async Task Search_StoreWithoutAnIndex_SaysToBuildIt()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => SearchAsync([new Knowledge("Contracts", string.Empty, [])], "Anything"));

        Assert.Equal("The store \"Contracts\" has no search index yet.", exception.Message);
    }

    [Fact]
    public async Task Search_StoreOfAnotherWorkspace_IsNotFound()
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.Workspaces.Add(new Workspace { Id = Guid.NewGuid(), Name = "Other", CreatedAt = _host.Time.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync(Ct);

        var exception = await Assert.ThrowsAsync<WidgetException>(
            () => SearchAsync([new Knowledge("Theirs", string.Empty, [])], "Anything"));

        Assert.Equal("This workspace has no document store named \"Theirs\".", exception.Message);
    }

    [Fact]
    public async Task Build_ConfidentialStoreWithAnExternalModel_IsRefused()
    {
        await SetAsync(store =>
        {
            store.Sensitivity = Sensitivity.Confidential;
            store.IndexCredential = "Hosted";
        });

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(BuildAsync);

        Assert.Contains("\"Contracts\" is Confidential", exception.Message, StringComparison.Ordinal);
        Assert.Contains("\"Hosted\" is external", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_ConfidentialStoreWhoseModelBecameExternal_IsRefused()
    {
        await AddAsync("acme.md", "Acme.");
        await BuildAsync();
        await SetAsync(store =>
        {
            store.Sensitivity = Sensitivity.Confidential;
            store.IndexCredential = "Hosted";
        });

        var exception = await Assert.ThrowsAsync<WidgetException>(() => SearchAsync([new Knowledge("Contracts", string.Empty, [])], "Acme"));

        Assert.Contains("only go to a local embedding model", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Build_WithoutSettings_SaysToChooseTheModel()
    {
        await SetAsync(store => store.IndexModel = null);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(BuildAsync);

        Assert.Equal("Choose the search index's connection and embedding model first.", exception.Message);
    }

    [Fact]
    public async Task Build_EmptyFile_IndexesNothingAndReportsNoProblem()
    {
        await AddAsync("empty.md", " ");

        var result = await BuildAsync();

        Assert.Equal((1, 1, 0), (result.Files, result.Indexed, result.Chunks));
    }

    [Fact]
    public async Task Index_RemoveAndClear_DropPassages()
    {
        await AddAsync("acme.md", "Acme.");
        await AddAsync("globex.md", "Globex.");
        await BuildAsync();
        await using var scope = _host.CreateScope();
        var index = scope.ServiceProvider.GetRequiredService<IVectorIndex>();
        var storeId = (await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().DocumentStores.SingleAsync(Ct)).Id;

        await index.RemoveFilesAsync(storeId, ["acme.md", "never-indexed.md"], Ct);
        Assert.Equal(new IndexCounts(1, 1), await index.CountAsync(storeId, Ct));
        await index.ClearAsync(storeId, Ct);
        Assert.Equal(new IndexCounts(0, 0), await index.CountAsync(storeId, Ct));
    }

    [Fact]
    public async Task Search_VectorsOfAnotherLength_SaysToRebuild()
    {
        await AddAsync("acme.md", "Acme.");
        await BuildAsync();
        await using var scope = _host.CreateScope();
        var index = scope.ServiceProvider.GetRequiredService<IVectorIndex>();
        var storeId = (await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().DocumentStores.SingleAsync(Ct)).Id;

        await Assert.ThrowsAsync<InvalidOperationException>(() => index.SearchAsync(storeId, [1f, 0f], _ => true, 3, Ct));
    }

    [Fact]
    public async Task EchoEmbeddings_AreUnitLengthAndStable()
    {
        await using var scope = _host.CreateScope();
        var generator = await scope.ServiceProvider.GetRequiredService<IEmbeddingProvider>().GetAsync(new CredentialRef("Echo"), Ct);

        var first = await generator.GenerateAsync(["Acme ends in 2027", "Acme ends in 2027", ""], cancellationToken: Ct);

        Assert.Equal(first[0].Vector.ToArray(), first[1].Vector.ToArray());
        Assert.Equal(1, Math.Sqrt(first[0].Vector.ToArray().Sum(value => value * value)), 3);
        Assert.All(first[2].Vector.ToArray(), value => Assert.Equal(0, value));
    }

    private async Task AddAsync(string path, string text)
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var store = await db.DocumentStores.SingleAsync(Ct);
        var provider = scope.ServiceProvider.GetRequiredService<FolderStoreProvider>();
        if (path.LastIndexOf('/') is var slash and > 0)
        {
            Directory.CreateDirectory(Path.Join(provider.UploadsFolderOf(store), path[..slash]));
        }

        await provider.UploadAsync(store, path, new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), Ct);
    }

    private async Task<IndexBuildResult> BuildAsync()
    {
        await using var scope = _host.CreateScope();
        var store = await scope.ServiceProvider.GetRequiredService<NeuRailDbContext>().DocumentStores.SingleAsync(Ct);
        return await scope.ServiceProvider.GetRequiredService<SearchIndexBuilder>().BuildAsync(store, Ct);
    }

    private async Task<IReadOnlyList<KnowledgePassage>> SearchAsync(IReadOnlyList<Knowledge> sources, string question)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IKnowledgeSearch>().SearchAsync(sources, question, 5, Ct);
    }

    private async Task SetAsync(Action<DocumentStore> change)
    {
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        change(await db.DocumentStores.SingleAsync(Ct));
        await db.SaveChangesAsync(Ct);
    }
}
