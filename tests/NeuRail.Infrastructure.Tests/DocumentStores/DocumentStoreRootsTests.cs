using NeuRail.Infrastructure.DocumentStores;
using NeuRail.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace NeuRail.Infrastructure.Tests.DocumentStores;

/// <summary>The administrator's roots (Q20): never the data directory, except its documents folder.</summary>
public sealed class DocumentStoreRootsTests : IDisposable
{
    private readonly string _base = Path.Join(Path.GetTempPath(), "neurail-roots-tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _links = [];

    private string Data => Path.Join(_base, "data");

    public void Dispose()
    {
        // Links first, on their own, so the recursive delete never meets one.
        foreach (var link in _links.Where(link => Directory.Exists(link) || File.Exists(link)))
        {
            Directory.Delete(link);
        }

        if (Directory.Exists(_base))
        {
            Directory.Delete(_base, recursive: true);
        }
    }

    [Fact]
    public void None_GivesTheDocumentsFolder()
    {
        var roots = Create();

        var root = Assert.Single(roots.All);
        Assert.Equal((DocumentStoreRoots.DefaultName, Path.Join(Data, "documents"), false), (root.Name, root.FullPath, root.IsNetwork));
    }

    [Fact]
    public void CreateDefaultFolder_MakesTheDocumentsFolder()
    {
        Create().CreateDefaultFolder();

        Assert.True(Directory.Exists(Path.Join(Data, "documents")));
    }

    [Fact]
    public void CreateDefaultFolder_OtherRoots_CreatesNothing()
    {
        Create(("Share", Path.Join(_base, "share"), true)).CreateDefaultFolder();

        Assert.False(Directory.Exists(Path.Join(Data, "documents")));
    }

    [Fact]
    public void Configured_ResolvesRelativePathsAgainstTheDataDirectory()
    {
        var roots = Create(("Team share", Path.Join(_base, "share"), true), ("Reports", "documents/reports", false));

        Assert.Equal(
            [("Team share", Path.Join(_base, "share"), true), ("Reports", Path.Join(Data, "documents", "reports"), false)],
            roots.All.Select(root => (root.Name, root.FullPath, root.IsNetwork)));
        Assert.Equal("Team share", roots.Find("TEAM SHARE")?.Name);
        Assert.Null(roots.Find("Other"));
        Assert.Null(roots.Find(null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("keys")]
    [InlineData("files")]
    [InlineData("flowchemy.db")]
    [InlineData("..")]
    public void Configured_DataDirectoryOrItsParts_AreRefused(string relative)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Create(("Bad", Path.Join(Data, relative), false)));

        Assert.Contains("data directory", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"\\?\C:\share")]
    [InlineData(@"\\.\C:\share")]
    [InlineData("//?/C:/share")]
    public void Configured_DevicePath_IsRefused(string path)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Create(("Bad", path, false)));

        Assert.Contains("device path", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Configured_DataDirectoryInAnotherCase_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => Create(("Bad", Path.Join(Data.ToUpperInvariant(), "keys"), false)));
    }

    [Theory]
    [InlineData("", "x")]
    [InlineData("Name", "")]
    public void Configured_WithoutNameOrPath_IsRefused(string name, string path)
    {
        Assert.Throws<InvalidOperationException>(() => Create((name, path, false)));
    }

    [Fact]
    public void Configured_TwoOfOneName_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => Create(("Share", Path.Join(_base, "a"), false), ("share", Path.Join(_base, "b"), false)));
    }

    [Fact]
    public void Configured_LongOrControlName_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => Create((new string('n', DocumentStoreRoots.MaxNameLength + 1), Path.Join(_base, "a"), false)));
        Assert.Throws<InvalidOperationException>(() => Create(("a\tb", Path.Join(_base, "a"), false)));
    }

    [Theory]
    [InlineData("keys")]
    [InlineData("keys/sub")]
    [InlineData("not-yet")]
    [InlineData("")]
    public void Configured_LinkInAParentLeadingIntoTheDataDirectory_IsRefused(string below)
    {
        Directory.CreateDirectory(Path.Join(Data, "keys", "sub"));
        var link = Path.Join(_base, "outside", "link");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        CreateDirectoryLinkOrSkip(link, Data);

        var exception = Assert.Throws<InvalidOperationException>(() => Create(("Bad", Path.Join(link, below), false)));

        Assert.Contains("data directory", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Configured_LinkInAParentLeadingIntoTheDocumentsFolder_IsAllowed()
    {
        Directory.CreateDirectory(Path.Join(Data, "documents", "team"));
        var link = Path.Join(_base, "outside", "link");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        CreateDirectoryLinkOrSkip(link, Path.Join(Data, "documents"));

        var root = Assert.Single(Create(("Team", Path.Join(link, "team"), false)).All);

        Assert.Equal(Path.Join(link, "team"), root.FullPath);
    }

    [Fact]
    public void Constructor_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new DocumentStoreRoots(null!, Options.Create(new DocumentStoreOptions())));
        Assert.Throws<ArgumentNullException>(() => new DocumentStoreRoots(Options.Create(new StorageOptions()), null!));
    }

    // A symbolic link, or on Windows without the right to make one, a junction (which needs no admin rights).
    private void CreateDirectoryLinkOrSkip(string link, string target)
    {
        _links.Add(link);
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Skip($"This system doesn't allow creating a directory link here: {exception.Message}");
            }
        }

        using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        mklink.WaitForExit();
        if (mklink.ExitCode != 0 || !Directory.Exists(link))
        {
            Assert.Skip("Windows allowed neither a symbolic link (needs admin rights or Developer Mode) nor a junction here.");
        }
    }

    private DocumentStoreRoots Create(params (string Name, string Path, bool Network)[] roots)
    {
        var options = new DocumentStoreOptions();
        options.Roots.AddRange(roots.Select(root => new DocumentStoreRootOptions { Name = root.Name, Path = root.Path, Network = root.Network }));
        return new DocumentStoreRoots(Options.Create(new StorageOptions { DataDirectory = Data }), Options.Create(options));
    }
}
