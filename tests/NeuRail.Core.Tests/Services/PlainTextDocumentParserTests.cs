using System.Text;
using NeuRail.Core.Services;

namespace NeuRail.Core.Tests.Services;

public sealed class PlainTextDocumentParserTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Extensions_Always_AreMarkdownAndText()
    {
        Assert.Equal([".md", ".txt"], new PlainTextDocumentParser().Extensions);
    }

    [Fact]
    public async Task ParseAsync_Utf8Text_ReturnsADocumentNamedAfterTheFile()
    {
        using var content = Utf8("# Notes\nCafé ☕");

        var document = await new PlainTextDocumentParser().ParseAsync(content, "notes.md", Token);

        Assert.Equal("notes.md", document.Name);
        Assert.Equal("# Notes\nCafé ☕", document.Content);
    }

    [Fact]
    public async Task ParseAsync_WindowsAndOldMacLineEndings_NormalizesThemToLf()
    {
        using var content = Utf8("one\r\ntwo\rthree\n");

        var document = await new PlainTextDocumentParser().ParseAsync(content, "lines.txt", Token);

        Assert.Equal("one\ntwo\nthree\n", document.Content);
    }

    [Fact]
    public async Task ParseAsync_ByteOrderMarks_AreHonouredAndRemoved()
    {
        using var utf8 = new MemoryStream([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("Hello")]);
        using var utf16 = new MemoryStream([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Hello")]);
        var parser = new PlainTextDocumentParser();

        Assert.Equal("Hello", (await parser.ParseAsync(utf8, "a.txt", Token)).Content);
        Assert.Equal("Hello", (await parser.ParseAsync(utf16, "b.txt", Token)).Content);
    }

    [Fact]
    public async Task ParseAsync_Always_LeavesTheStreamOpenForTheCaller()
    {
        using var content = Utf8("text");

        await new PlainTextDocumentParser().ParseAsync(content, "a.txt", Token);

        Assert.True(content.CanRead);
    }

    [Fact]
    public async Task ParseAsync_Cancelled_Throws()
    {
        using var content = Utf8("text");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new PlainTextDocumentParser().ParseAsync(content, "a.txt", new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task ParseAsync_NullArguments_Throw()
    {
        using var content = Utf8("text");
        var parser = new PlainTextDocumentParser();

        await Assert.ThrowsAsync<ArgumentNullException>(() => parser.ParseAsync(null!, "a.txt", Token));
        await Assert.ThrowsAsync<ArgumentNullException>(() => parser.ParseAsync(content, null!, Token));
    }

    private static MemoryStream Utf8(string text) => new(Encoding.UTF8.GetBytes(text));
}
