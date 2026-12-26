using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Tests.Descriptions;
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
        Assert.True(table.TotalRows > 1);
    }

    [Fact]
    public async Task Read_Folder_NotConfirmed_IsRefused()
    {
        var read = await ReadAsync(Photos with { Ontology = "Staff", Thing = "Photo" });

        Assert.Equal(["name", "link"], read.Columns.Select(column => column.Name));
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "HR", Path = "photos/old/", Ontology = "Staff" }));
        await Assert.ThrowsAsync<WidgetException>(() => ReadAsync(new DataTableQuery { Store = "HR", Path = "/", Ontology = "Staff" }));
    }

    [Fact]
    public async Task Read_Folder_NameConfidential_MasksItsPlaceToo()
    {
        await AddAsync("Secret", "slots: [name, link]", "name: { identifier: true, annotations: { neurail.sensitivity: confidential } }\n  link: {}");
        // The name is hidden and not asked for: its place still spells it.
        await AddAsync("PlaceOnly", "slots: [name, link]", "name: { annotations: { neurail.sensitivity: confidential, neurail.status: draft } }\n  link: {}");

        Assert.Equal(["name", "link"], await MaskedAsync(Photos with { Ontology = "Secret" }));
        Assert.Equal(["link"], await MaskedAsync(Photos with { Ontology = "PlaceOnly" }));
        Assert.Empty(await MaskedAsync(Photos with { Ontology = "Staff" }));
        Assert.Empty(await MaskedAsync(Photos));
    }

    [Fact]
    public async Task Read_Folder_NamesLookPersonal_MasksEveryColumn()
    {
        await AddPeopleAsync();
        await AddAsync("PlaceOnly", "slots: [link]", "link: {}", "people/");

        Assert.Equal(["name", "file", "link"], await MaskedAsync(Photos with { Path = "people/" }));
        Assert.Equal(["link"], await MaskedAsync(Photos with { Path = "people/", Ontology = "PlaceOnly" }));
    }

    /// <summary>What a person lowers stays lowered (R6.9): reads that find the names again don't mask it.</summary>
    [Fact]
    public async Task Read_Folder_APersonLoweredItsNames_TheyShow()
    {
        await AddPeopleAsync();
        await MaskedAsync(Photos with { Path = "people/" });

        await _host.SayAsync("$store:HR", "people/", SourceSaying.Lower("name"));
        Assert.Equal(["file", "link"], await MaskedAsync(Photos with { Path = "people/" }));

        await SayAgainAsync("name", "file", "link");
        Assert.Empty(await MaskedAsync(Photos with { Path = "people/" }));
    }

    [Fact]
    public async Task Read_Folder_TheOntologyShowsItsNames_TheyShow()
    {
        // With their ending these names still look personal, so file is found where the ontology says nothing of it.
        await AddPeopleAsync("ana@example.com", "bo@example.com", "cy@example.com", "di@example.com");
        await AddAsync("Shown", "slots: [name, file, link]", "name: { annotations: { neurail.sensitivity: internal } }\n  file: {}\n  link: {}", "people/");

        Assert.Equal(["file", "link"], await MaskedAsync(Photos with { Path = "people/", Ontology = "Shown" }));
    }

    /// <summary>What a person marks Confidential stays masked whatever else says it may show, so no other column spells it.</summary>
    [Theory]
    [InlineData("name", "file")]
    [InlineData("file", "name")]
    public async Task Read_Folder_APersonMarkedOneSpelling_TheOtherStaysMasked(string marked, string shown)
    {
        await AddPeopleAsync("ana", "bo");
        await AddAsync("One", $"slots: [{shown}]", $"{shown}: {{ annotations: {{ neurail.sensitivity: internal }} }}", "people/");

        await _host.SayAsync("$store:HR", "people/", SourceSaying.Raise(marked), SourceSaying.Lower(shown), SourceSaying.Lower("link"));

        Assert.Equal(["name", "file", "link"], await MaskedAsync(Photos with { Path = "people/" }));
        Assert.Equal([shown], await MaskedAsync(Photos with { Path = "people/", Ontology = "One" }));
    }

    [Fact]
    public async Task Read_Folder_LongerThanAListing_IsTruncated()
    {
        var root = string.Empty;
        await using (var scope = _host.CreateScope())
        {
            root = scope.ServiceProvider.GetRequiredService<DocumentStoreRoots>().Find("Documents")!.FullPath;
        }

        for (var i = 0; i < DocumentStoreProvider.MaxEntries; i++)
        {
            await File.WriteAllBytesAsync(Path.Join(root, "photos", $"x{i}.jpg"), [1], Token);
        }

        // The listing holds 500 entries, one of them the subfolder.
        var table = await ReadAsync(Photos);

        Assert.True(table.Rows.Count < DocumentStoreProvider.MaxEntries);
        Assert.True(table.Truncated);
    }

    private async Task AddAsync(string name, string slots, string details, string folder = "photos/") => await ChangeAsync(async db =>
    {
        db.Ontologies.Add(new OntologyRecord
        {
            Id = Guid.NewGuid(),
            Name = name,
            Document = $"classes:\n  Photo: {{ {slots}, annotations: {{ neurail.source: \"$store:HR\", neurail.table: {folder}, neurail.status: confirmed }} }}\nslots:\n  {details}\n",
        });
        await db.SaveChangesAsync(Token);
    });

    // Files called by what looks personal, an ID number unless said.
    private async Task AddPeopleAsync(params string[] names)
    {
        await using var scope = _host.CreateScope();
        var stores = scope.ServiceProvider.GetRequiredService<IDocumentStores>();
        Directory.CreateDirectory(Path.Join(scope.ServiceProvider.GetRequiredService<DocumentStoreRoots>().Find("Documents")!.FullPath, "people"));
        foreach (var name in names.Length > 0 ? names : ["123-45-6789", "223-45-6789", "323-45-6789", "423-45-6789"])
        {
            await stores.AddAsync("HR", $"people/{name}.jpg", new MemoryStream([1]), Token);
        }
    }

    private Task SayAgainAsync(params string[] columns) => _host.SayAsync("$store:HR", "people/", [.. columns.Select(SourceSaying.Lower)]);

    private async Task<IEnumerable<string>> MaskedAsync(DataTableQuery query) =>
        (await ReadAsync(query)).Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name);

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
