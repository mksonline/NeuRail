using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>A folder of a store read as a table (Q7 of M21): a row per file, by the store's own rules, and only as an ontology confirms it.</summary>
public sealed class FolderReadTests : IAsyncLifetime
{
    private TestHost _host = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DataTableQuery Photos => new() { Store = "HR", Path = "photos/" };

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync();
        await using var scope = _host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        db.DocumentStores.Add(new DocumentStore { Id = Guid.NewGuid(), Name = "HR", Kind = DocumentStoreKind.Local, Root = "Documents", CanAdd = true, IncludeSubfolders = true, FileTypes = ".jpg,.png" });
        db.Ontologies.Add(new OntologyRecord
        {
            Id = Guid.NewGuid(),
            Name = "Staff",
            Document = """
                classes:
                  Photo: { slots: [name, link], annotations: { neurail.source: "$store:HR", neurail.table: photos/, neurail.status: confirmed } }
                  Old: { slots: [name], annotations: { neurail.source: "$store:HR", neurail.table: photos/old/, neurail.status: draft } }
                slots:
                  name: { identifier: true }
                  link: {}
                """.ReplaceLineEndings("\n"),
        });
        await db.SaveChangesAsync(Token);
        var stores = scope.ServiceProvider.GetRequiredService<IDocumentStores>();
        Directory.CreateDirectory(Path.Join(scope.ServiceProvider.GetRequiredService<DocumentStoreRoots>().Find("Documents")!.FullPath, "photos", "old"));
        foreach (var path in new[] { "photos/101.jpg", "photos/007.jpg", "photos/old/99.jpg" })
        {
            await stores.AddAsync("HR", path, new MemoryStream([1, 2, 3]), Token);
        }
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Read_Folder_GivesARowPerFile()
    {
        var table = await ReadAsync(Photos);

        Assert.Equal([("name", ColumnType.Text), ("file", ColumnType.Text), ("link", ColumnType.Text)], table.Columns.Select(column => (column.Name, column.Type)));
        Assert.Equal([["007", "007.jpg", "$store:HR/photos/007.jpg"], ["101", "101.jpg", "$store:HR/photos/101.jpg"]], table.Rows.OrderBy(row => (string)row[0]!, StringComparer.Ordinal));
        Assert.False(table.Truncated);
    }

    [Fact]
    public async Task Read_Folder_LeavesOutSubfolders() =>
        Assert.DoesNotContain((await ReadAsync(Photos)).Rows, row => ((string)row[2]!).Contains("old", StringComparison.Ordinal));

    [Theory]
    [InlineData("HR", "videos/")]
    [InlineData("HR", "../")]
    [InlineData("Gone", "photos/")]
    [InlineData("", "photos/")]
    public async Task Read_Folder_Missing_IsRefused(string store, string path) =>
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = store, Path = path }));

    [Fact]
    public async Task Read_Folder_NotOffered_IsRefused()
    {
        await ChangeAsync(db => db.DocumentStores.ExecuteUpdateAsync(set => set.SetProperty(row => row.IncludeSubfolders, false), Token));

        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Photos));
    }

    [Fact]
    public async Task Read_Folder_FileTypeNotOffered_IsLeftOut()
    {
        await ChangeAsync(db => db.DocumentStores.ExecuteUpdateAsync(set => set.SetProperty(row => row.FileTypes, ".png"), Token));

        Assert.Empty((await ReadAsync(Photos)).Rows);
    }

    [Fact]
    public async Task Read_Folder_OtherWorkspace_IsRefused()
    {
        await ChangeAsync(async db =>
        {
            var other = new Workspace { Id = Guid.NewGuid(), Name = "Other", CreatedAt = DateTime.UtcNow };
            db.Workspaces.Add(other);
            await db.SaveChangesAsync(Token);
            await db.DocumentStores.ExecuteUpdateAsync(set => set.SetProperty(row => row.WorkspaceId, other.Id), Token);
        });

        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(Photos));
    }

    [Fact]
    public async Task Read_Folder_MoreFilesThanTheCap_IsTruncated()
    {
        var table = await ReadAsync(Photos with { MaxRows = 1 });

        Assert.Single(table.Rows);
        Assert.True(table.Truncated);
    }

    [Fact]
    public async Task Read_Folder_NotConfirmed_IsRefused()
    {
        var read = await ReadAsync(Photos with { Ontology = "Staff", Thing = "Photo" });

        Assert.Equal(["name", "link"], read.Columns.Select(column => column.Name));
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "HR", Path = "photos/old/", Ontology = "Staff" }));
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "HR", Path = "/", Ontology = "Staff" }));
    }

    private async Task ChangeAsync(Func<NeuRailDbContext, Task> change)
    {
        await using var scope = _host.CreateScope();
        await change(scope.ServiceProvider.GetRequiredService<NeuRailDbContext>());
    }

    private async Task<Table> ReadAsync(DataTableQuery query)
    {
        await using var scope = _host.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDataTableSource>().ReadAsync(query, Token);
    }
}
