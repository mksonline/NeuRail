using NeuRail.Core.Data;
using NeuRail.Core.Services;

namespace NeuRail.Core.Tests.Services;

public sealed class DocumentParserRegistryTests
{
    [Theory]
    [InlineData("sample.md")]
    [InlineData("NOTES.MD")]
    [InlineData("report.final.txt")]
    public void Find_SupportedExtension_ReturnsItsParserIgnoringCase(string fileName)
    {
        var parser = new PlainTextDocumentParser();
        var registry = new DocumentParserRegistry([parser]);

        Assert.Same(parser, registry.Find(fileName));
    }

    [Theory]
    [InlineData("report.pdf")]
    [InlineData("README")]
    [InlineData("")]
    public void Find_UnsupportedOrMissingExtension_ReturnsNull(string fileName)
    {
        var registry = new DocumentParserRegistry([new PlainTextDocumentParser()]);

        Assert.Null(registry.Find(fileName));
    }

    [Fact]
    public void Extensions_SeveralParsers_AreListedAlphabetically()
    {
        var registry = new DocumentParserRegistry([new FakeParser(".pdf"), new PlainTextDocumentParser()]);

        Assert.Equal([".md", ".pdf", ".txt"], registry.Extensions);
    }

    [Fact]
    public void Constructor_TwoParsersForOneExtension_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() => new DocumentParserRegistry([new PlainTextDocumentParser(), new FakeParser(".md")]));

        Assert.Contains("\".md\"", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("md")]
    [InlineData(".")]
    [InlineData(".MD")]
    [InlineData(".tar.gz")]
    [InlineData("")]
    public void Constructor_MalformedExtension_Throws(string extension)
    {
        Assert.Throws<ArgumentException>(() => new DocumentParserRegistry([new FakeParser(extension)]));
    }

    [Fact]
    public void Arguments_Null_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new DocumentParserRegistry(null!));
        Assert.Throws<ArgumentNullException>(() => new DocumentParserRegistry([]).Find(null!));
    }

    private sealed class FakeParser(string extension) : IDocumentParser
    {
        public IReadOnlyList<string> Extensions { get; } = [extension];

        public Task<Document> ParseAsync(Stream content, string fileName, CancellationToken cancellationToken) =>
            Task.FromResult(new Document(fileName, string.Empty));
    }
}
