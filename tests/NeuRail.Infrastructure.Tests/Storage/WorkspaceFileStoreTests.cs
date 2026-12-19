using System.Text;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.Storage;

public sealed class WorkspaceFileStoreTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly TempDirectory _data = new();
    private readonly Guid _workspace;
    private readonly Guid _project;

    public WorkspaceFileStoreTests()
    {
        _workspace = _database.AddWorkspace();
        _project = _database.AddProject(_workspace).Id;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddAsync_Upload_IsStoredUnderARandomNameAndReadBack()
    {
        await using var db = _database.CreateContext(_workspace);
        var store = Store(db);

        var file = await store.AddAsync(_project, "../../notes.md", Utf8("# Notes"), Token);

        Assert.Equal("../../notes.md", file.FileName);
        Assert.Equal(7, file.Length);
        Assert.Equal(Path.Join(_data.Path, "files", _workspace.ToString("N"), file.Id.ToString("N")), store.PathOf(file));
        await using var content = await store.OpenReadAsync(new FileRef(file.Id.ToString(), file.FileName), Token);
        using var reader = new StreamReader(content);
        Assert.Equal("# Notes", await reader.ReadToEndAsync(Token));
    }

    [Fact]
    public async Task OpenReadAsync_FileOfAnotherWorkspace_IsNotFound()
    {
        StoredFile file;
        await using (var db = _database.CreateContext(_workspace))
        {
            file = await Store(db).AddAsync(_project, "notes.md", Utf8("secret"), Token);
        }

        await using var other = _database.CreateContext(_database.AddWorkspace("Other"));

        await Assert.ThrowsAsync<FileNotFoundException>(() => Store(other).OpenReadAsync(new FileRef(file.Id.ToString(), "notes.md"), Token));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("4b0c6bd2-3f73-4b8e-9d55-0f0b6f1a6a10")]
    public async Task OpenReadAsync_UnknownId_IsNotFound(string id)
    {
        await using var db = _database.CreateContext(_workspace);

        await Assert.ThrowsAsync<FileNotFoundException>(() => Store(db).OpenReadAsync(new FileRef(id, "x.md"), Token));
    }

    [Fact]
    public async Task OpenReadAsync_ContentMissingFromDisk_IsNotFound()
    {
        await using var db = _database.CreateContext(_workspace);
        var store = Store(db);
        var file = await store.AddAsync(_project, "notes.md", Utf8("x"), Token);
        File.Delete(store.PathOf(file));

        await Assert.ThrowsAsync<FileNotFoundException>(() => store.OpenReadAsync(new FileRef(file.Id.ToString(), "notes.md"), Token));
    }

    [Fact]
    public async Task AddAsync_WithoutAWorkspace_IsRefused()
    {
        await using var db = _database.CreateContext(null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Store(db).AddAsync(_project, "notes.md", Utf8("x"), Token));
    }

    [Fact]
    public async Task AddAsync_Cancelled_LeavesNoFileAndNoRecord()
    {
        await using var db = _database.CreateContext(_workspace);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Store(db).AddAsync(_project, "notes.md", Utf8("x"), new CancellationToken(canceled: true)));

        Assert.Empty(db.Files);
        Assert.Empty(Directory.EnumerateFiles(_data.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DeleteAsync_File_RemovesTheRecordAndTheContent()
    {
        await using var db = _database.CreateContext(_workspace);
        var store = Store(db);
        var file = await store.AddAsync(_project, "notes.md", Utf8("x"), Token);

        await store.DeleteAsync(file, Token);

        Assert.Empty(db.Files);
        Assert.False(File.Exists(store.PathOf(file)));
    }

    [Fact]
    public async Task DeleteContent_FilesOfADeletedProject_RemovesTheirContent()
    {
        await using var db = _database.CreateContext(_workspace);
        var store = Store(db);
        var first = await store.AddAsync(_project, "a.md", Utf8("a"), Token);
        var second = await store.AddAsync(_project, "b.txt", Utf8("b"), Token);

        store.DeleteContent([first, second]);

        Assert.False(File.Exists(store.PathOf(first)));
        Assert.False(File.Exists(store.PathOf(second)));
    }

    [Fact]
    public async Task Arguments_Null_Throw()
    {
        await using var db = _database.CreateContext(_workspace);
        var store = Store(db);

        await Assert.ThrowsAsync<ArgumentNullException>(() => store.AddAsync(_project, null!, Utf8("x"), Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => store.AddAsync(_project, "a.md", null!, Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => store.DeleteAsync(null!, Token));
        Assert.Throws<ArgumentNullException>(() => store.DeleteContent(null!));
        Assert.Throws<ArgumentNullException>(() => store.PathOf(null!));
    }

    public void Dispose()
    {
        _database.Dispose();
        _data.Dispose();
    }

    private static MemoryStream Utf8(string text) => new(Encoding.UTF8.GetBytes(text));

    private WorkspaceFileStore Store(NeuRailDbContext db) =>
        new(db, Options.Create(new StorageOptions { DataDirectory = _data.Path }), FixedTimeProvider.Default);
}
