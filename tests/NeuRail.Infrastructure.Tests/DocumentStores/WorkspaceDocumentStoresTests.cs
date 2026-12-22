using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.DocumentStores;

/// <summary>
/// Widgets reach stores through <see cref="WorkspaceDocumentStores"/>: by name (with or without <c>$store:</c>), only in
/// the run's workspace, and with a store's refusals turned into widget errors with advice.
/// </summary>
public sealed class WorkspaceDocumentStoresTests : IDisposable
{
    private readonly string _base = Path.Join(Path.GetTempPath(), "neurail-workspace-stores", Guid.NewGuid().ToString("N"));
    private readonly TestDatabase _database = new();
    private readonly Guid _workspace;
    private readonly DocumentStoreProviders _providers;

    public WorkspaceDocumentStoresTests()
    {
        var options = new DocumentStoreOptions { MaxFileBytes = 64 };
        var storage = Options.Create(new StorageOptions { DataDirectory = Path.Join(_base, "data") });
        _providers = new DocumentStoreProviders([new FolderStoreProvider(new DocumentStoreRoots(storage, Options.Create(options)), Options.Create(options), storage)]);
        _workspace = _database.AddWorkspace();
        using var db = _database.CreateContext(_workspace);
        db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), WorkspaceId = _workspace, Name = "Notes", Kind = DocumentStoreKind.Uploaded, Folder = string.Empty, CanAdd = true });
        db.SaveChanges();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _database.Dispose();
        if (Directory.Exists(_base))
        {
            Directory.Delete(_base, recursive: true);
        }
    }

    [Fact]
    public async Task AddListAndRead_ByReferenceOrName_RoundTrip()
    {
        await using var db = _database.CreateContext(_workspace);
        var stores = new WorkspaceDocumentStores(db, _providers);

        await stores.AddAsync("$store:Notes", "summary.md", new MemoryStream("Hello"u8.ToArray()), Ct);
        var items = await stores.ListAsync("Notes", string.Empty, Ct);
        await using var read = await stores.OpenReadAsync("notes", "summary.md", Ct);

        var item = Assert.Single(items);
        Assert.Equal(new StoreItem("summary.md", false, 5), item with { Modified = null });
        Assert.NotNull(item.Modified); // the file's last-write time, so the step cache can check it (DEC-092)
        Assert.Equal("Hello", await new StreamReader(read).ReadToEndAsync(Ct));
    }

    [Fact]
    public async Task OpenRead_UnknownStore_SaysToAddIt()
    {
        await using var db = _database.CreateContext(_workspace);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WorkspaceDocumentStores(db, _providers).OpenReadAsync("$store:Missing", "a.md", Ct));

        Assert.Contains("no document store named \"Missing\"", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Document Stores page", exception.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenRead_StoreOfAnotherWorkspace_IsUnknown()
    {
        await using var db = _database.CreateContext(_database.AddWorkspace("Other"));

        await Assert.ThrowsAsync<WidgetException>(() => new WorkspaceDocumentStores(db, _providers).ListAsync("Notes", string.Empty, Ct));
    }

    [Fact]
    public async Task Sensitivity_OwnStore_IsItsLabel()
    {
        await using (var setup = _database.CreateContext(_workspace))
        {
            setup.DocumentStores.Single().Sensitivity = Sensitivity.Confidential;
            await setup.SaveChangesAsync(Ct);
        }

        await using var db = _database.CreateContext(_workspace);

        Assert.Equal(Sensitivity.Confidential, await new WorkspaceDocumentStores(db, _providers).SensitivityAsync("$store:Notes", Ct));
    }

    [Fact]
    public async Task Sensitivity_StoreOfAnotherWorkspace_IsUnknown()
    {
        await using var db = _database.CreateContext(_database.AddWorkspace("Other"));

        await Assert.ThrowsAsync<WidgetException>(() => new WorkspaceDocumentStores(db, _providers).SensitivityAsync("Notes", Ct));
    }

    [Theory]
    [InlineData("missing.md", "pick a path it lists")]
    [InlineData("../escape.md", "without . or .. parts")]
    public async Task OpenRead_StoreRefuses_BecomesAWidgetErrorWithAdvice(string path, string advice)
    {
        await using var db = _database.CreateContext(_workspace);

        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WorkspaceDocumentStores(db, _providers).OpenReadAsync("Notes", path, Ct));

        Assert.StartsWith("Document store \"Notes\": ", exception.Message, StringComparison.Ordinal);
        Assert.Contains(advice, exception.Recommendation, StringComparison.Ordinal);
        Assert.IsType<DocumentStoreException>(exception.InnerException);
    }

    [Fact]
    public async Task Add_ExistingOrTooLarge_IsRefusedWithAdvice()
    {
        await using var db = _database.CreateContext(_workspace);
        var stores = new WorkspaceDocumentStores(db, _providers);
        await stores.AddAsync("Notes", "a.md", new MemoryStream("one"u8.ToArray()), Ct);

        var exists = await Assert.ThrowsAsync<WidgetException>(() => stores.AddAsync("Notes", "a.md", new MemoryStream("two"u8.ToArray()), Ct));
        var large = await Assert.ThrowsAsync<WidgetException>(() => stores.AddAsync("Notes", "b.md", new MemoryStream(new byte[100]), Ct));

        Assert.Contains("never overwrites", exists.Recommendation, StringComparison.Ordinal);
        Assert.Equal("Use a smaller file, or ask an administrator to raise the limit on a store file's size.", large.Recommendation);
    }
}
