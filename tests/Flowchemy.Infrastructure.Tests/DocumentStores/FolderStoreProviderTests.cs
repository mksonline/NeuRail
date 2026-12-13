using Flowchemy.Infrastructure.Data;
using Flowchemy.Infrastructure.DocumentStores;
using Flowchemy.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace Flowchemy.Infrastructure.Tests.DocumentStores;

/// <summary>
/// Local and network stores (R1.40, Q20): Browse, Test, read and add inside the store's folder only, by its rules:
/// subfolders, hidden names, file types, links, the size limit and read-only stores.
/// </summary>
public sealed class FolderStoreProviderTests : IDisposable
{
    private const long Limit = 64;
    private readonly string _base = Path.Join(Path.GetTempPath(), "flowchemy-store-tests", Guid.NewGuid().ToString("N"));
    private readonly FolderStoreProvider _provider;

    public FolderStoreProviderTests()
    {
        var options = new DocumentStoreOptions { MaxFileBytes = Limit };
        options.Roots.Add(new DocumentStoreRootOptions { Name = "Docs", Path = Path.Join(_base, "root") });
        options.Roots.Add(new DocumentStoreRootOptions { Name = "Share", Path = Path.Join(_base, "share"), Network = true });
        var storage = Options.Create(new StorageOptions { DataDirectory = Path.Join(_base, "data") });
        var roots = new DocumentStoreRoots(storage, Options.Create(options));
        _provider = new FolderStoreProvider(roots, Options.Create(options), storage);
        Write("root/top.md", "top");
        Write("root/top.txt", "text");
        Write("root/image.png", "png");
        Write("root/.hidden.md", "hidden");
        Write("root/Contracts/offer.md", "offer");
        Write("root/Contracts/2026/deep.md", "deep");
        Write("root/.git/config.md", "git");
        Write("outside.md", "outside");
        Write("elsewhere/outside.md", "outside");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_base))
        {
            Directory.Delete(_base, recursive: true);
        }
    }

    [Fact]
    public void Handles_LocalAndNetwork()
    {
        Assert.True(_provider.Handles(DocumentStoreKind.Local));
        Assert.True(_provider.Handles(DocumentStoreKind.Network));
        Assert.False(_provider.Handles(DocumentStoreKind.OneDrive));
    }

    [Fact]
    public async Task Browse_WithoutSubfolders_ListsOnlyVisibleFilesOfItsTypes()
    {
        var entries = await _provider.BrowseAsync(Store(), null, Ct);

        Assert.Equal([("top.md", false), ("top.txt", false)], entries.Select(entry => (entry.Name, entry.IsFolder)));
        Assert.Equal(3, entries[0].Size);
    }

    [Fact]
    public async Task Browse_WithSubfolders_ListsFoldersFirstAndOpensThem()
    {
        var store = Store(subfolders: true);

        var top = await _provider.BrowseAsync(store, string.Empty, Ct);
        var inside = await _provider.BrowseAsync(store, "Contracts", Ct);

        Assert.Equal(["Contracts", "top.md", "top.txt"], top.Select(entry => entry.Name));
        Assert.Equal([("2026", "Contracts/2026", true), ("offer.md", "Contracts/offer.md", false)], inside.Select(entry => (entry.Name, entry.Path, entry.IsFolder)));
    }

    [Fact]
    public async Task Browse_StoreOnASubfolder_SeesOnlyThatFolder()
    {
        var entries = await _provider.BrowseAsync(Store(folder: "Contracts"), null, Ct);

        Assert.Equal(["offer.md"], entries.Select(entry => entry.Name));
    }

    [Fact]
    public async Task Browse_SubfolderWhenNotIncluded_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(Store(), "Contracts", Ct));

        Assert.Equal(DocumentStoreError.NotAllowed, exception.Error);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../..")]
    [InlineData("Contracts/../..")]
    [InlineData("..\\")]
    [InlineData("C:/")]
    public async Task Browse_PathThatClimbsOut_IsRefused(string path)
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(Store(subfolders: true), path, Ct));

        Assert.Equal(DocumentStoreError.InvalidPath, exception.Error);
        Assert.DoesNotContain(_base, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Browse_HiddenFolder_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(Store(subfolders: true), ".git", Ct));

        Assert.Equal(DocumentStoreError.NotAllowed, exception.Error);
    }

    [Fact]
    public async Task Browse_MissingFolder_IsNotFoundWithoutTheServerPath()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(Store(subfolders: true), "Nope", Ct));

        Assert.Equal(DocumentStoreError.NotFound, exception.Error);
        Assert.DoesNotContain(_base, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Browse_RootNoLongerConfigured_IsUnavailable()
    {
        var store = Store();
        store.Root = "Gone";

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(store, null, Ct));

        Assert.Equal(DocumentStoreError.Unavailable, exception.Error);
    }

    [Fact]
    public async Task Browse_RootOfTheOtherKind_IsUnavailable()
    {
        var store = Store();
        store.Root = "Share";

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(store, null, Ct));

        Assert.Equal(DocumentStoreError.Unavailable, exception.Error);
    }

    [Fact]
    public async Task Browse_LinkOutOfTheRoot_IsNeitherListedNorFollowed()
    {
        var link = Path.Join(_base, "root", "Escape");
        try
        {
            Directory.CreateSymbolicLink(link, Path.Join(_base, "elsewhere"));
        }
        catch (Exception refused) when (refused is UnauthorizedAccessException or IOException)
        {
            Assert.Skip("This system doesn't let the test create a symbolic link.");
        }

        var store = Store(subfolders: true);

        Assert.DoesNotContain(await _provider.BrowseAsync(store, null, Ct), entry => entry.Name == "Escape");
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(store, "Escape", Ct));
        Assert.Equal(DocumentStoreError.NotAllowed, exception.Error);
        await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.OpenReadAsync(store, "Escape/outside.md", Ct));
    }

    [Fact]
    public async Task Paths_ThroughHiddenOrSystemNames_AreRefused()
    {
        Write("root/Private/secret.md", "secret");
        var folder = new DirectoryInfo(Path.Join(_base, "root", "Private"));
        folder.Attributes |= FileAttributes.Hidden;
        if (!new DirectoryInfo(folder.FullName).Attributes.HasFlag(FileAttributes.Hidden))
        {
            Assert.Skip("This system keeps no hidden attribute apart from a leading dot.");
        }

        var store = Store(subfolders: true);

        Assert.DoesNotContain(await _provider.BrowseAsync(store, null, Ct), entry => entry.Name == "Private");
        var browse = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.BrowseAsync(store, "Private", Ct));
        var read = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.OpenReadAsync(store, "Private/secret.md", Ct));
        Assert.Equal((DocumentStoreError.NotAllowed, DocumentStoreError.NotAllowed), (browse.Error, read.Error));
    }

    [Fact]
    public async Task Paths_ThroughAShortAlias_AreRefused()
    {
        Write("root/Longer Folder Name/inside.md", "inside");
        var shortName = new DirectoryInfo(Path.Join(_base, "root")).EnumerateDirectories("LONGER~1").FirstOrDefault();
        if (shortName is null)
        {
            Assert.Skip("This volume keeps no 8.3 short names.");
        }

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.OpenReadAsync(Store(subfolders: true), "LONGER~1/inside.md", Ct));

        Assert.Equal(DocumentStoreError.NotAllowed, exception.Error);
    }

    [Fact]
    public async Task OpenRead_FileOfTheStore_ReadsIt()
    {
        await using var stream = await _provider.OpenReadAsync(Store(subfolders: true), "Contracts/offer.md", Ct);

        Assert.Equal("offer", await new StreamReader(stream).ReadToEndAsync(Ct));
    }

    [Theory]
    [InlineData("image.png", DocumentStoreError.NotAllowed)]
    [InlineData(".hidden.md", DocumentStoreError.NotAllowed)]
    [InlineData("Contracts/offer.md", DocumentStoreError.NotAllowed)]
    [InlineData("../outside.md", DocumentStoreError.InvalidPath)]
    [InlineData("", DocumentStoreError.InvalidPath)]
    [InlineData("missing.md", DocumentStoreError.NotFound)]
    public async Task OpenRead_Refused_SaysWhy(string path, DocumentStoreError error)
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.OpenReadAsync(Store(), path, Ct));

        Assert.Equal(error, exception.Error);
    }

    [Fact]
    public async Task OpenRead_LargerThanTheLimit_IsRefused()
    {
        Write("root/big.md", new string('x', (int)Limit + 1));

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.OpenReadAsync(Store(), "big.md", Ct));

        Assert.Equal(DocumentStoreError.TooLarge, exception.Error);
    }

    [Fact]
    public async Task Add_ReadOnlyStore_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.AddAsync(Store(), "new.md", Text("x"), Ct));

        Assert.Equal(DocumentStoreError.NotAllowed, exception.Error);
        Assert.False(File.Exists(Path.Join(_base, "root", "new.md")));
    }

    [Fact]
    public async Task Add_NewFile_WritesIt()
    {
        await _provider.AddAsync(Store(canAdd: true, subfolders: true), "Contracts/new.md", Text("hello"), Ct);

        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Join(_base, "root", "Contracts", "new.md"), Ct));
    }

    [Fact]
    public async Task Add_ExistingFile_IsNeverOverwritten()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.AddAsync(Store(canAdd: true), "top.md", Text("changed"), Ct));

        Assert.Equal(DocumentStoreError.AlreadyExists, exception.Error);
        Assert.Equal("top", await File.ReadAllTextAsync(Path.Join(_base, "root", "top.md"), Ct));
    }

    [Fact]
    public async Task Add_LargerThanTheLimit_LeavesNoFile()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.AddAsync(Store(canAdd: true), "big.md", Text(new string('x', (int)Limit + 1)), Ct));

        Assert.Equal(DocumentStoreError.TooLarge, exception.Error);
        Assert.False(File.Exists(Path.Join(_base, "root", "big.md")));
    }

    [Fact]
    public async Task Add_MissingFolder_IsNotCreated()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.AddAsync(Store(canAdd: true, subfolders: true), "New/file.md", Text("x"), Ct));

        Assert.Equal(DocumentStoreError.NotFound, exception.Error);
        Assert.False(Directory.Exists(Path.Join(_base, "root", "New")));
    }

    [Fact]
    public async Task Add_FileTypeNotOffered_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.AddAsync(Store(canAdd: true), "run.exe", Text("x"), Ct));

        Assert.Equal(DocumentStoreError.NotAllowed, exception.Error);
    }

    [Fact]
    public async Task Test_ReadableFolder_Succeeds()
    {
        var result = await _provider.TestAsync(Store(), Ct);

        Assert.Equal((true, "The folder can be read."), (result.Success, result.Message));
    }

    [Fact]
    public async Task Test_StoreThatAdds_ChecksWritingAndLeavesNothing()
    {
        var result = await _provider.TestAsync(Store(canAdd: true), Ct);

        Assert.True(result.Success);
        Assert.Contains("added", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Join(_base, "root")), file => Path.GetFileName(file).StartsWith(".flowchemy-test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Test_MissingFolder_FailsWithoutTheServerPath()
    {
        var result = await _provider.TestAsync(Store(folder: "Nope"), Ct);

        Assert.False(result.Success);
        Assert.DoesNotContain(_base, result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Test_RootGone_FailsAsAResult()
    {
        var store = Store();
        store.Root = "Gone";

        var result = await _provider.TestAsync(store, Ct);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task Methods_NullArguments_Throw()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => _provider.TestAsync(null!, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _provider.BrowseAsync(null!, null, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _provider.OpenReadAsync(null!, "a.md", Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _provider.AddAsync(Store(canAdd: true), "a.md", null!, Ct));
    }

    [Fact]
    public async Task Upload_UploadedStore_LandsInItsOwnFolderUnderTheDataDirectory()
    {
        var store = Uploaded();

        await _provider.UploadAsync(store, "brief.md", Text("hello"), Ct);

        var folder = _provider.UploadsFolderOf(store);
        Assert.StartsWith(Path.Join(_base, "data", "store-files"), folder, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Join(folder, "brief.md"), Ct));
        Assert.Equal(["brief.md"], (await _provider.BrowseAsync(store, null, Ct)).Select(entry => entry.Name));
    }

    [Fact]
    public async Task Upload_ExistingFile_NeverOverwrites()
    {
        var store = Uploaded();
        await _provider.UploadAsync(store, "brief.md", Text("one"), Ct);

        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.UploadAsync(store, "brief.md", Text("two"), Ct));

        Assert.Equal(DocumentStoreError.AlreadyExists, exception.Error);
    }

    [Theory]
    [InlineData("../escape.md", DocumentStoreError.InvalidPath)]
    [InlineData("tool.exe", DocumentStoreError.NotAllowed)]
    public async Task Upload_BadPathOrType_IsRefused(string path, DocumentStoreError error)
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.UploadAsync(Uploaded(), path, Text("x"), Ct));

        Assert.Equal(error, exception.Error);
    }

    [Fact]
    public async Task Upload_OtherKindOfStore_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<DocumentStoreException>(() => _provider.UploadAsync(Store(canAdd: true), "brief.md", Text("x"), Ct));

        Assert.Equal(DocumentStoreError.NotAllowed, exception.Error);
    }

    [Fact]
    public async Task DeleteUpload_ExistingAndMissing()
    {
        var store = Uploaded();
        await _provider.UploadAsync(store, "brief.md", Text("one"), Ct);

        _provider.DeleteUpload(store, "brief.md");

        Assert.Empty(await _provider.BrowseAsync(store, null, Ct));
        Assert.Equal(DocumentStoreError.NotFound, Assert.Throws<DocumentStoreException>(() => _provider.DeleteUpload(store, "brief.md")).Error);
        Assert.Equal(DocumentStoreError.NotAllowed, Assert.Throws<DocumentStoreException>(() => _provider.DeleteUpload(Store(), "offer.md")).Error);
    }

    [Fact]
    public async Task DeleteUploadsFolder_RemovesTheFiles_AndLeavesOtherStores()
    {
        var store = Uploaded();
        await _provider.UploadAsync(store, "brief.md", Text("one"), Ct);
        var folder = _provider.UploadsFolderOf(store);

        _provider.DeleteUploadsFolder(store);
        _provider.DeleteUploadsFolder(Store());

        Assert.False(Directory.Exists(folder));
        Assert.True(File.Exists(Path.Join(_base, "root", "top.md")));
    }

    private static DocumentStore Uploaded() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Uploads",
        Kind = DocumentStoreKind.Uploaded,
        Folder = string.Empty,
    };

    private static MemoryStream Text(string text) => new(System.Text.Encoding.UTF8.GetBytes(text));

    private static DocumentStore Store(string folder = "", bool subfolders = false, bool canAdd = false) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Docs",
        Kind = DocumentStoreKind.Local,
        Root = "Docs",
        Folder = folder,
        IncludeSubfolders = subfolders,
        CanAdd = canAdd,
    };

    private void Write(string relative, string text)
    {
        var path = Path.Join(_base, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
