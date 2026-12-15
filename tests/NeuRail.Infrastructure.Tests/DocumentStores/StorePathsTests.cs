using NeuRail.Infrastructure.DocumentStores;

namespace NeuRail.Infrastructure.Tests.DocumentStores;

/// <summary>The path rules of document stores (R1.40, Q20): a path never climbs out, names a drive, a device or a stream.</summary>
public sealed class StorePathsTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(" / ", "")]
    [InlineData("Contracts", "Contracts")]
    [InlineData("/Contracts/2026/", "Contracts/2026")]
    [InlineData("a b/c-d_e.f", "a b/c-d_e.f")]
    [InlineData("Ünïcode/名前", "Ünïcode/名前")]
    public void TryNormalize_AllowedPath_IsWrittenOneWay(string? path, string expected)
    {
        Assert.True(StorePaths.TryNormalize(path, out var normalized, out var problem));
        Assert.Equal((expected, (string?)null), (normalized, problem));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/../b")]
    [InlineData("a/./b")]
    [InlineData("a\\b")]
    [InlineData("..\\secret")]
    [InlineData("C:/Windows")]
    [InlineData("C:")]
    [InlineData("notes.md:secret")]
    [InlineData("a//b")]
    [InlineData("name.")]
    [InlineData("name /b")]
    [InlineData("a/ b")]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("Com1.md")]
    [InlineData("lpt9")]
    [InlineData("CONIN$")]
    [InlineData("conout$.md")]
    [InlineData("COM¹")]
    [InlineData("lpt³.txt")]
    [InlineData("con .txt")]
    [InlineData("NUL  .md")]
    [InlineData("a/aux .tar.gz")]
    [InlineData("nul.")]
    [InlineData("tab\there")]
    [InlineData("new\nline")]
    [InlineData("wh?t")]
    [InlineData("a*b")]
    [InlineData("<x>")]
    [InlineData("pi|pe")]
    [InlineData("quo\"te")]
    public void TryNormalize_RefusedPath_SaysWhy(string path)
    {
        Assert.False(StorePaths.TryNormalize(path, out var normalized, out var problem));
        Assert.Equal(string.Empty, normalized);
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Theory]
    [InlineData("con .txt")]
    [InlineData("Nul .txt")]
    [InlineData("com1 . md")]
    public void TryNormalize_DeviceNameWithTrailingSpaces_IsADeviceName(string name)
    {
        Assert.False(StorePaths.TryNormalize(name, out _, out var problem));
        Assert.Contains("device name", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("console.txt")]
    [InlineData("con-notes.md")]
    [InlineData("a con.txt")]
    public void TryNormalize_NameStartingLikeADevice_IsAllowed(string name) =>
        Assert.True(StorePaths.TryNormalize(name, out _, out _));

    [Fact]
    public void TryNormalize_TooLongOrTooDeep_IsRefused()
    {
        Assert.False(StorePaths.TryNormalize(new string('a', StorePaths.MaxLength + 1), out _, out _));
        Assert.False(StorePaths.TryNormalize(new string('a', StorePaths.MaxNameLength + 1), out _, out _));
        Assert.False(StorePaths.TryNormalize(string.Join('/', Enumerable.Repeat("a", StorePaths.MaxDepth + 1)), out _, out _));
        Assert.True(StorePaths.TryNormalize(string.Join('/', Enumerable.Repeat("a", StorePaths.MaxDepth)), out _, out _));
    }

    [Fact]
    public void TryNormalize_Problem_LeavesOutControlCharacters()
    {
        StorePaths.TryNormalize("bad\u001b[31m:name", out _, out var problem);

        Assert.DoesNotContain('\u001b', problem!);
    }

    [Theory]
    [InlineData("", "/")]
    [InlineData("a", "a")]
    [InlineData("a/b.md", "a/b.md")]
    public void Shown_NormalizedPath_ShowsTheRootAsASlash(string normalized, string expected) =>
        Assert.Equal(expected, StorePaths.Shown(normalized));

    [Fact]
    public void Names_And_Combine_WorkWithTheEmptyPath()
    {
        Assert.Empty(StorePaths.Names(string.Empty));
        Assert.Equal(["a", "b"], StorePaths.Names("a/b"));
        Assert.Equal("a/b", StorePaths.Combine("a", "b"));
        Assert.Equal("b", StorePaths.Combine(string.Empty, "b"));
        Assert.Equal("a", StorePaths.Combine("a", string.Empty));
    }

    [Theory]
    [InlineData(new[] { ".md", "TXT", " .Csv " }, new[] { ".md", ".txt", ".csv" })]
    [InlineData(new[] { ".md", ".MD" }, new[] { ".md" })]
    [InlineData(new string[0], new[] { ".md", ".txt", ".pdf", ".docx", ".pptx", ".xlsx", ".csv", ".tsv" })]
    public void TryParseFileTypes_Allowed_IsLowercaseAndUnique(string[] types, string[] expected)
    {
        Assert.True(StorePaths.TryParseFileTypes(types, out var parsed, out _));
        Assert.Equal(expected, parsed);
    }

    [Theory]
    [InlineData(".")]
    [InlineData(".m d")]
    [InlineData("../md")]
    [InlineData(".toolongextension12")]
    [InlineData(".*")]
    public void TryParseFileTypes_Refused_SaysWhy(string type)
    {
        Assert.False(StorePaths.TryParseFileTypes([type], out _, out var problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void TryParseFileTypes_TooMany_IsRefused()
    {
        var types = Enumerable.Range(0, StorePaths.MaxFileTypes + 1).Select(i => $".t{i}");

        Assert.False(StorePaths.TryParseFileTypes(types, out _, out _));
        Assert.True(StorePaths.TryParseFileTypes(null, out var defaults, out _));
        Assert.Equal(StorePaths.DefaultFileTypes, defaults);
    }

    [Theory]
    [InlineData("notes.md", true)]
    [InlineData("NOTES.MD", true)]
    [InlineData("notes.md.exe", false)]
    [InlineData("notes", false)]
    [InlineData(".md", false)]
    public void HasType_ComparesTheExtension(string name, bool expected)
    {
        Assert.Equal(expected, StorePaths.HasType(name, [".md", ".txt"]));
    }

    [Fact]
    public void IsHidden_DotNames()
    {
        Assert.True(StorePaths.IsHidden(".git"));
        Assert.False(StorePaths.IsHidden("notes.md"));
    }
}
