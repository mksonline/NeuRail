using NeuRail.Infrastructure.Search;

namespace NeuRail.Infrastructure.Tests.Search;

/// <summary>Automatic chunking (R2.2): by pages, slides, sheets, headings and rows, with the source of each passage.</summary>
public sealed class TextChunkerTests
{
    [Fact]
    public void Split_PdfPages_KeepTheirPageNumbers()
    {
        var chunks = TextChunker.Split("[Page 1]\nIntro.\n\n[Page 2]\nTerms end in 2027.\n");

        Assert.Equal([("Intro.", "Page 1"), ("Terms end in 2027.", "Page 2")], chunks.Select(chunk => (chunk.Text, chunk.Location)));
    }

    [Fact]
    public void Split_Slides_KeepTheirNumbersAndHeadingsLeadThePassage()
    {
        var chunks = TextChunker.Split("## Slide 1\n\nWelcome\n\n## Slide 2\n\n# Budget\n\nWe spend 5.\n");

        Assert.Equal([("Welcome", "Slide 1"), ("Budget\n\nWe spend 5.", "Slide 2")], chunks.Select(chunk => (chunk.Text, chunk.Location)));
    }

    [Fact]
    public void Split_Table_RepeatsTheHeaderAndNamesTheRows()
    {
        var rows = string.Join("\n", Enumerable.Range(1, 30).Select(row => $"| r{row} | {row} |"));
        var chunks = TextChunker.Split($"## Sheet: Q3\n\n| region | sales |\n| --- | --- |\n{rows}\n");

        Assert.Equal(["Sheet: Q3, rows 1–25", "Sheet: Q3, rows 26–30"], chunks.Select(chunk => chunk.Location));
        Assert.All(chunks, chunk => Assert.StartsWith("| region | sales |\n| --- | --- |", chunk.Text, StringComparison.Ordinal));
        Assert.EndsWith("| r30 | 30 |", chunks[1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Split_CsvTable_HasRowsWithoutASheet()
    {
        var chunks = TextChunker.Split("| a | b |\n| --- | --- |\n| 1 | 2 |\n");

        Assert.Equal("Rows 1–1", Assert.Single(chunks).Location);
    }

    [Fact]
    public void Split_LongText_CutsNearTheTargetWithAnOverlap()
    {
        var paragraphs = string.Join("\n\n", Enumerable.Range(1, 40).Select(number => $"Paragraph {number} says something useful about the contract terms."));
        var chunks = TextChunker.Split(paragraphs);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk => Assert.InRange(chunk.Text.Length, 1, TextChunker.TargetLength * 2));
        var lastWords = chunks[0].Text[^30..];
        Assert.Contains(lastWords, chunks[1].Text, StringComparison.Ordinal);
        Assert.All(chunks, chunk => Assert.Null(chunk.Location));
    }

    [Fact]
    public void Split_OneVeryLongParagraph_IsCutAtSentences()
    {
        var text = string.Concat(Enumerable.Repeat("This sentence is about forty characters. ", 200));
        var chunks = TextChunker.Split(text);

        Assert.True(chunks.Count >= 4);
        Assert.All(chunks.SkipLast(1), chunk => Assert.EndsWith(".", chunk.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void Split_EmptyOrBlank_GivesNothing()
    {
        Assert.Empty(TextChunker.Split(string.Empty));
        Assert.Empty(TextChunker.Split("\n\n  \n"));
    }
}
