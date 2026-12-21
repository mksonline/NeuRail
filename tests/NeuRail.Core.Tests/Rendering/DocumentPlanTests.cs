using NeuRail.Core.Data;
using NeuRail.Core.Rendering;

namespace NeuRail.Core.Tests.Rendering;

/// <summary>The shared document plan (R3.19): the Markdown subset it reads, the Markdown it writes, and its link rules.</summary>
public sealed class DocumentPlanTests
{
    [Fact]
    public void Parse_Blocks_ReadsHeadingsParagraphsListsTablesAndCode()
    {
        var result = MarkdownBlocks.Parse("""
            # Title
            Some **bold** and *italic* and `code`.
            continued line

            - one
            - two
              still two
            1. first
            2. second

            | client | value |
            |---|---:|
            | Acme | 12 |

            ```
            x = 1
            ```
            > quoted
            ---
            """);

        Assert.Empty(result.LeftOut);
        Assert.Collection(
            result.Blocks,
            block => Assert.Equal((1, "Title"), (((HeadingBlock)block).Level, TextRun.Plain(((HeadingBlock)block).Runs))),
            block =>
            {
                var runs = ((ParagraphBlock)block).Runs;
                Assert.Equal("Some bold and italic and code. continued line", TextRun.Plain(runs));
                Assert.Contains(runs, run => run is { Text: "bold", Bold: true });
                Assert.Contains(runs, run => run is { Text: "italic", Italic: true });
                Assert.Contains(runs, run => run is { Text: "code", Code: true });
            },
            block =>
            {
                Assert.False(((ListBlock)block).Ordered);
                Assert.Equal(["one", "two still two"], ((ListBlock)block).Items.Select(TextRun.Plain));
            },
            block => Assert.Equal((true, 2), (((ListBlock)block).Ordered, ((ListBlock)block).Items.Count)),
            block =>
            {
                Assert.Equal(["client", "value"], ((TableBlock)block).Header);
                Assert.Equal(["Acme", "12"], ((TableBlock)block).Rows[0]);
            },
            block => Assert.True(((ParagraphBlock)block).IsCode),
            block => Assert.Equal("quoted", TextRun.Plain(((ParagraphBlock)block).Runs)));
    }

    [Fact]
    public void Parse_Links_KeepsHttpHttpsAndMailtoOnly()
    {
        var result = MarkdownBlocks.Parse("[a](https://example.com) [b](mailto:x@y.io) [c](javascript:alert(1)) [d](file:///etc/passwd) <https://auto.io>");

        var runs = ((ParagraphBlock)Assert.Single(result.Blocks)).Runs;
        Assert.Equal(["https://example.com", "mailto:x@y.io", "https://auto.io"], runs.Select(run => run.Link).OfType<string>());
        Assert.Equal("a b c d https://auto.io", TextRun.Plain(runs));
        Assert.Contains("links that aren't http, https or mailto", result.LeftOut);
    }

    [Fact]
    public void Parse_HtmlAndImages_AreLeftOutAndNoted()
    {
        var result = MarkdownBlocks.Parse("<div onclick=\"x()\">\n\nText <b>bold</b> ![chart](https://x.io/c.png)");

        var text = TextRun.Plain(((ParagraphBlock)Assert.Single(result.Blocks)).Runs);
        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        Assert.DoesNotContain("x.io", text, StringComparison.Ordinal);
        Assert.Contains("raw HTML", result.LeftOut);
        Assert.Contains("images", result.LeftOut);
    }

    [Fact]
    public void Parse_EmptyOrHuge_IsSafe()
    {
        Assert.Empty(MarkdownBlocks.Parse(null).Blocks);
        Assert.Empty(MarkdownBlocks.Parse("   \n\n").Blocks);
        Assert.NotEmpty(MarkdownBlocks.Parse(new string('a', MarkdownBlocks.MaxLength + 10)).LeftOut);
    }

    [Fact]
    public void Parse_BackslashEscapes_KeepTheMarkAsText()
    {
        var result = MarkdownBlocks.Parse(@"\\ \` \* \_ \{ \} \[ \] \( \) \# \+ \- \. \! \| \< \> \a");

        Assert.Equal(@"\ ` * _ { } [ ] ( ) # + - . ! | < > \a", TextRun.Plain(((ParagraphBlock)Assert.Single(result.Blocks)).Runs));
    }

    [Fact]
    public void Parse_UnclosedFenceAndControlCharacters_KeepsTheCodeWithoutThem()
    {
        var result = MarkdownBlocks.Parse("~~~\nx\u0007 = 1\n\ty");

        var run = Assert.Single(((ParagraphBlock)Assert.Single(result.Blocks)).Runs);
        Assert.Equal(("x = 1\n\ty", true), (run.Text, run.Code));
    }

    [Fact]
    public void Parse_TableEdgeCases_PadsShortRowsAndKeepsEscapedPipes()
    {
        var result = MarkdownBlocks.Parse("a | b\n--- | ---\n1 |\nx \\| y | z \\|\nafter");

        var table = (TableBlock)result.Blocks[0];
        Assert.Equal(["a", "b"], table.Header);
        Assert.Equal(["1", ""], table.Rows[0]);
        Assert.Equal(["x | y", "z |"], table.Rows[1]);
        Assert.Equal("after", TextRun.Plain(((ParagraphBlock)result.Blocks[1]).Runs));
    }

    [Fact]
    public void Parse_OnlyAComment_GivesNoParagraph()
    {
        var result = MarkdownBlocks.Parse("x <!-- note -->\n\n<!-- only -->");

        Assert.Equal("x ", TextRun.Plain(((ParagraphBlock)Assert.Single(result.Blocks)).Runs));
        Assert.Equal(["raw HTML"], result.LeftOut);
    }

    [Theory]
    [InlineData("snake_case_name", "snake_case_name", false)]
    [InlineData("_lean_ and *a * b*", "lean and a * b", true)]
    [InlineData("**open and ** done", "open and  done", false)]
    [InlineData("a * b", "a * b", false)]
    public void Parse_Emphasis_OpensOnlyWhereItCloses(string markdown, string text, bool italic)
    {
        var runs = ((ParagraphBlock)Assert.Single(MarkdownBlocks.Parse(markdown).Blocks)).Runs;

        Assert.Equal(text, TextRun.Plain(runs));
        Assert.Equal(italic, runs.Any(run => run.Italic));
    }

    [Fact]
    public void Parse_TooManyBlocks_KeepsTheFirst()
    {
        var result = MarkdownBlocks.Parse(string.Join("\n\n", Enumerable.Range(1, DocumentPlan.MaxBlocks + 5).Select(n => $"p{n}")));

        Assert.Equal(DocumentPlan.MaxBlocks, result.Blocks.Count);
    }

    [Theory]
    [InlineData("https://example.com/a?b=1", true)]
    [InlineData("http://x.io", true)]
    [InlineData("mailto:a@b.io", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,x", false)]
    [InlineData("/relative", false)]
    [InlineData("https://x.io/a b", false)]
    [InlineData("https://x.io/\"onmouseover", false)]
    [InlineData(null, false)]
    public void IsAllowed_Link_OnlyAbsoluteHttpHttpsOrMailto(string? address, bool allowed) =>
        Assert.Equal(allowed, DocumentLinks.IsAllowed(address));

    [Fact]
    public void IsAllowed_TooLong_IsRefused() =>
        Assert.False(DocumentLinks.IsAllowed("https://x.io/" + new string('a', DocumentLinks.MaxLength)));

    [Fact]
    public void Write_Plan_GivesGfmWithEscapedTextAndRightAlignedNumbers()
    {
        var plan = new DocumentPlan("Report", [
            new HeadingBlock(2, [new TextRun("Risks")]),
            new ParagraphBlock([new TextRun("a*b "), new TextRun("bold") { Bold = true }, new TextRun(" "), new TextRun("site") { Link = "https://x.io" }]),
            new ListBlock(true, [[new TextRun("one")], [new TextRun("two")]]),
            new TableBlock("Clients", ["client", "value"], [["A|B", "12"]]) { NumberColumns = [false, true] },
            new ParagraphBlock([new TextRun("x = 1\ny = 2") { Code = true }]),
        ]);

        var markdown = MarkdownWriter.Write(plan);

        Assert.Equal(
            "# Report\n\n## Risks\n\na\\*b **bold** [site](https://x.io)\n\n1. one\n2. two\n\n**Clients**\n\n| client | value |\n| --- | ---: |\n| A\\|B | 12 |\n\n```\nx = 1\ny = 2\n```\n",
            markdown);
    }

    [Fact]
    public void Write_Chart_BecomesItsDataAsATable()
    {
        var spec = new ChartSpec(ChartKind.Bar, "Value", "client", "value", ["Acme", "Bolt"], [new ChartSeries("value", [12m, null])]);

        var markdown = MarkdownWriter.Write(new DocumentPlan(string.Empty, [new ChartBlock(spec)]));

        Assert.Contains("**Chart: Value**", markdown, StringComparison.Ordinal);
        Assert.Contains("| Acme | 12 |", markdown, StringComparison.Ordinal);
        Assert.Contains("| Bolt |  |", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void From_Table_MasksConfidentialCellsAndMarksVisibleNumberColumns()
    {
        var table = new Table(
            "People",
            [new("name", ColumnType.Text), new("salary", ColumnType.Number) { Sensitivity = Sensitivity.Confidential }, new("age", ColumnType.Number)],
            [["Ana", 90000m, 40m]]);

        var block = TableBlock.From(table);

        Assert.Equal("People", block.Caption);
        Assert.Equal(["Ana", SensitivityHints.Mask, "40"], block.Rows[0]);
        Assert.Equal([false, false, true], block.NumberColumns); // a masked column holds text, not numbers
    }

    [Fact]
    public void Hash_SamePlan_IsStable_AndChangesWithTheContent()
    {
        DocumentPlan Plan(string text) => new("T", [new ParagraphBlock([new TextRun(text)])]);

        Assert.Equal(Plan("a").Hash(), Plan("a").Hash());
        Assert.NotEqual(Plan("a").Hash(), Plan("b").Hash());
    }
}
