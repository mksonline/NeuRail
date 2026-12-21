using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Infrastructure.Documents;
using UglyToad.PdfPig;
using C = DocumentFormat.OpenXml.Drawing.Charts;

namespace NeuRail.Infrastructure.Tests.Documents;

/// <summary>
/// The document writers (R3.3, R3.19): a Word file that Open XML validates, with native charts and their workbook, links
/// only where allowed; a PDF that PdfPig reads back, in the standard fonts, with charts as vectors.
/// </summary>
public sealed class DocumentWriterTests
{
    private static readonly IReadOnlyList<string> Labels = ["Acme", "Bolt", "Core"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<ChartKind> Kinds => [ChartKind.Bar, ChartKind.Stacked, ChartKind.Line, ChartKind.Scatter, ChartKind.Pie];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WriteDocx_EachChartKind_IsValidWithANativeChartAndItsWorkbook(ChartKind kind)
    {
        using var output = new MemoryStream();

        var notes = await new DocumentWriter().WriteDocxAsync(Plan(Chart(kind)), output, Token);

        Assert.Empty(notes);
        output.Position = 0;
        using var document = WordprocessingDocument.Open(output, false);
        Assert.Equal(string.Empty, string.Join("\n", new OpenXmlValidator().Validate(document, Token).Select(error => $"{error.Path?.XPath}: {error.Description}")));
        var chart = Assert.Single(document.MainDocumentPart!.ChartParts);
        var embedded = Assert.IsType<EmbeddedPackagePart>(chart.EmbeddedPackagePart);
        await using var workbook = embedded.GetStream();
        using var sheet = SpreadsheetDocument.Open(workbook, false);
        Assert.Contains("2026", sheet.WorkbookPart!.WorksheetParts.Single().Worksheet!.InnerText, StringComparison.Ordinal); // a series name, in the header row
        var space = chart.ChartSpace!;
        Assert.NotNull(space.Descendants<C.ExternalData>().SingleOrDefault());
        Assert.Contains("Revenue", space.InnerText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteDocx_Text_UsesWordsStylesListsAndTables()
    {
        using var output = new MemoryStream();

        await new DocumentWriter().WriteDocxAsync(Plan(), output, Token);

        output.Position = 0;
        using var document = WordprocessingDocument.Open(output, false);
        Assert.Empty(new OpenXmlValidator().Validate(document, Token));
        var body = document.MainDocumentPart!.Document!.Body!;
        var styles = body.Descendants<ParagraphStyleId>().Select(style => style.Val!.Value).ToList();
        Assert.Equal(["Title", "Heading1", "ListParagraph", "ListParagraph", "ListParagraph", "ListParagraph", "Caption", "CodeBlock"], styles);
        Assert.Equal(3, body.Descendants<NumberingId>().Select(id => id.Val!.Value).Distinct().Count()); // bullets, and two numbered lists that each start at 1
        var table = Assert.Single(body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Table>());
        Assert.Equal(3, table.Elements<TableRow>().Count());
        Assert.NotNull(table.Elements<TableRow>().First().TableRowProperties!.GetFirstChild<TableHeader>());
        Assert.Contains("Two clients renew", body.InnerText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteDocx_Links_OnlyAllowedOnesBecomeHyperlinks()
    {
        var plan = new DocumentPlan(string.Empty, [new ParagraphBlock([
            new TextRun("ok") { Link = "https://example.com/a" },
            new TextRun(" bad") { Link = "javascript:alert(1)" },
            new TextRun(" mail") { Link = "mailto:a@b.io" },
        ])]);
        using var output = new MemoryStream();

        await new DocumentWriter().WriteDocxAsync(plan, output, Token);

        output.Position = 0;
        using var document = WordprocessingDocument.Open(output, false);
        Assert.Equal(["https://example.com/a", "mailto:a@b.io"], document.MainDocumentPart!.HyperlinkRelationships.Select(link => link.Uri.OriginalString));
        Assert.Equal(2, document.MainDocumentPart.Document!.Body!.Descendants<Hyperlink>().Count());
        Assert.Contains(" bad", document.MainDocumentPart.Document.Body.InnerText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteDocx_ControlCharacters_AreLeftOut()
    {
        var plan = new DocumentPlan("T\u0001", [new ParagraphBlock([new TextRun("a\u0002b\u000Bc")])]);
        using var output = new MemoryStream();

        await new DocumentWriter().WriteDocxAsync(plan, output, Token);

        output.Position = 0;
        using var document = WordprocessingDocument.Open(output, false);
        Assert.Contains("abc", document.MainDocumentPart!.Document!.Body!.InnerText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritePdf_Plan_ReadsBackWithItsTextLinksAndPages()
    {
        var blocks = new List<DocumentBlock>(Plan().Blocks) { new ParagraphBlock([new TextRun("policy") { Link = "https://example.com/p" }, new TextRun(" and "), new TextRun("evil") { Link = "javascript:x" }]) };
        blocks.AddRange(Enumerable.Range(1, 60).Select(i => (DocumentBlock)new ParagraphBlock([new TextRun($"Filler paragraph {i} with enough words to wrap across the width of the page more than once, so that pages break.")])));
        using var output = new MemoryStream();

        var notes = await new DocumentWriter().WritePdfAsync(new DocumentPlan("Renewal risks", blocks), output, Token);

        Assert.Empty(notes);
        using var pdf = PdfDocument.Open(output.ToArray());
        Assert.True(pdf.NumberOfPages > 1);
        var text = string.Join(" ", pdf.GetPages().Select(page => page.Text));
        Assert.Contains("Renewal risks", text, StringComparison.Ordinal);
        Assert.Contains("Two clients renew", text.Replace("  ", " ", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Acme", text, StringComparison.Ordinal);
        Assert.Contains("Filler paragraph 60", text, StringComparison.Ordinal);
        var links = pdf.GetPages().SelectMany(page => page.GetHyperlinks()).Select(link => link.Uri).ToList();
        Assert.Equal(["https://example.com/p"], links);
        Assert.Equal("Renewal risks", pdf.Information.Title);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WritePdf_EachChartKind_DrawsItWithItsLabels(ChartKind kind)
    {
        using var output = new MemoryStream();

        await new DocumentWriter().WritePdfAsync(Plan(Chart(kind)), output, Token);

        using var pdf = PdfDocument.Open(output.ToArray());
        var page = pdf.GetPage(1);
        Assert.Contains("Revenue", page.Text, StringComparison.Ordinal);
        Assert.Contains("Bolt", page.Text, StringComparison.Ordinal);
        Assert.NotEmpty(page.Paths);
    }

    [Fact]
    public async Task WritePdf_LongTable_RepeatsItsHeaderOnTheNextPage()
    {
        var rows = Enumerable.Range(1, 120).Select(i => (IReadOnlyList<string>)[$"client {i}", $"{i}"]).ToList();
        var plan = new DocumentPlan(string.Empty, [new TableBlock("Clients", ["name", "amount"], rows) { NumberColumns = [false, true] }]);
        using var output = new MemoryStream();

        await new DocumentWriter().WritePdfAsync(plan, output, Token);

        using var pdf = PdfDocument.Open(output.ToArray());
        Assert.True(pdf.NumberOfPages > 1);
        Assert.All(pdf.GetPages(), page => Assert.Contains("amount", page.Text, StringComparison.Ordinal));
        Assert.Contains("client 120", pdf.GetPage(pdf.NumberOfPages).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WritePdf_TextTheStandardFontsCantShow_IsReplacedAndNoted()
    {
        var plan = new DocumentPlan(string.Empty, [new ParagraphBlock([new TextRun("Café 中文 € — “ok”\tend")])]);
        using var output = new MemoryStream();

        var notes = await new DocumentWriter().WritePdfAsync(plan, output, Token);

        using var pdf = PdfDocument.Open(output.ToArray());
        Assert.Contains("Cafe ?? EUR — “ok”", pdf.GetPage(1).Text, StringComparison.Ordinal);
        Assert.Equal(2, notes.Count);
        Assert.Contains(notes, note => note.Contains("1 accented letter without the accent", StringComparison.Ordinal));
        Assert.Contains(notes, note => note.Contains("can't show 2 characters", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("plain", "plain", 0, 0)]
    [InlineData("é è ñ Å", "e e n A", 0, 4)]
    [InlineData("😀", "?", 1, 0)]
    [InlineData("a b­c", "a bc", 0, 0)]
    [InlineData("© ® ™ ½", "(c) (R) TM 1/2", 0, 0)]
    public void Printed_Text_KeepsWhatTheFontsShow(string text, string printed, int replaced, int accents)
    {
        var (r, a) = (0, 0);

        Assert.Equal(printed, PdfDocumentWriter.Printed(text, ref r, ref a));
        Assert.Equal((replaced, accents), (r, a));
    }

    [Fact]
    public void Data_ChartWithClashingNames_GetsUniqueColumns()
    {
        var spec = new ChartSpec(ChartKind.Bar, "T", "value", "value", ["a"], [new ChartSeries("value", [1m]), new ChartSeries(string.Empty, [2m])]);

        var table = NativeChartWriter.Data(spec);

        Assert.Equal(["value", "value (2)", "Series 2"], table.Columns.Select(column => column.Name));
    }

    private static ChartBlock Chart(ChartKind kind) => new(new ChartSpec(
        kind, "Revenue", "client", "amount", Labels,
        [new ChartSeries("2025", [10m, null, 30m]), new ChartSeries("2026", [12m, 22m, 28m])])
    { X = kind == ChartKind.Scatter ? [1m, 2m, 3m] : null });

    private static DocumentPlan Plan(params DocumentBlock[] extra) => new("Renewal risks", [
        new HeadingBlock(1, [new TextRun("Summary")]),
        new ParagraphBlock([new TextRun("Two "), new TextRun("clients") { Bold = true }, new TextRun(" renew.")]),
        new ListBlock(false, [[new TextRun("Acme")], [new TextRun("Bolt")]]),
        new ListBlock(true, [[new TextRun("first")]]),
        new ListBlock(true, [[new TextRun("again first")]]),
        new TableBlock("Clients", ["client", "amount"], [["Acme", "12"], ["Bolt", "5"]]) { NumberColumns = [false, true] },
        new ParagraphBlock([new TextRun("x = 1\ny = 2") { Code = true }]),
        .. extra,
    ]);
}
