using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Presentation;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Parsers;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace NeuRail.Infrastructure.Tests.Parsers;

/// <summary>
/// The M7 parsers turn PDF, Word, PowerPoint, Excel and CSV files into text an LLM reads well: headings, lists and
/// tables in Markdown, slides and sheets as sections, and unreadable files refused in NeuRail's own words.
/// </summary>
public sealed class DocumentParsersTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Pdf_TwoPages_MarksEachPage()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText("Hello first page", 12, new PdfPoint(50, 700), font);
        builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText("Second page text", 12, new PdfPoint(50, 700), font);

        var document = await new PdfDocumentParser().ParseAsync(new MemoryStream(builder.Build()), "report.pdf", Token);

        Assert.Equal("report.pdf", document.Name);
        Assert.Contains("[Page 1]", document.Content, StringComparison.Ordinal);
        Assert.Contains("Hello first page", document.Content, StringComparison.Ordinal);
        Assert.Contains("[Page 2]", document.Content, StringComparison.Ordinal);
        Assert.Contains("Second page text", document.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pdf_NotAPdf_IsRefusedWithAdvice()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => new PdfDocumentParser().ParseAsync(new MemoryStream("not a pdf"u8.ToArray()), "fake.pdf", Token));

        Assert.Equal("\"fake.pdf\" isn't a PDF file NeuRail can read.", exception.Message);
    }

    [Fact]
    public async Task Word_HeadingsListsAndTables_BecomeMarkdown()
    {
        var bytes = Package(stream =>
        {
            using var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document);
            word.AddMainDocumentPart().Document = new W.Document(new Body(
                Paragraph("Quarterly report", "Title"),
                Paragraph("Summary", "Heading1"),
                new W.Paragraph(new W.ParagraphProperties(new NumberingProperties()), new W.Run(new W.Text("First point"))),
                new W.Table(
                    new W.TableRow(new W.TableCell(new W.Paragraph(new W.Run(new W.Text("Name")))), new W.TableCell(new W.Paragraph(new W.Run(new W.Text("Sales"))))),
                    new W.TableRow(new W.TableCell(new W.Paragraph(new W.Run(new W.Text("Ada")))), new W.TableCell(new W.Paragraph(new W.Run(new W.Text("12"))))))));
        });

        var text = (await new WordDocumentParser().ParseAsync(new MemoryStream(bytes), "report.docx", Token)).Content;

        Assert.Contains("# Quarterly report", text, StringComparison.Ordinal);
        Assert.Contains("## Summary", text, StringComparison.Ordinal);
        Assert.Contains("- First point", text, StringComparison.Ordinal);
        Assert.Contains("| Name | Sales |", text, StringComparison.Ordinal);
        Assert.Contains("| Ada | 12 |", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Word_NotAZip_IsRefusedWithAdvice()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WordDocumentParser().ParseAsync(new MemoryStream("plain text"u8.ToArray()), "notes.docx", Token));

        Assert.Equal("\"notes.docx\" isn't a Word file NeuRail can read.", exception.Message);
        Assert.Contains("save it again as .docx", exception.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Spreadsheet_SheetsBecomeSectionsWithTables()
    {
        var bytes = Package(stream =>
        {
            using var excel = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook);
            var workbook = excel.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var sheetPart = workbook.AddNewPart<WorksheetPart>();
            sheetPart.Worksheet = new Worksheet(new SheetData(
                new S.Row(InlineCell("A1", "Name"), InlineCell("B1", "Paid")) { RowIndex = 1 },
                new S.Row(InlineCell("A2", "Ada"), new Cell { CellReference = "B2", DataType = CellValues.Boolean, CellValue = new CellValue("1") }) { RowIndex = 2 }));
            workbook.Workbook.AppendChild(new Sheets(new Sheet { Id = workbook.GetIdOfPart(sheetPart), SheetId = 1, Name = "Customers" }));
        });

        var text = (await new SpreadsheetDocumentParser().ParseAsync(new MemoryStream(bytes), "book.xlsx", Token)).Content;

        Assert.Contains("## Sheet: Customers", text, StringComparison.Ordinal);
        Assert.Contains("| Name | Paid |", text, StringComparison.Ordinal);
        Assert.Contains("| Ada | TRUE |", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Spreadsheet_SharedStringsDatesGapsAndHiddenSheets()
    {
        var bytes = Package(stream =>
        {
            using var excel = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook);
            var workbook = excel.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var strings = workbook.AddNewPart<SharedStringTablePart>();
            strings.SharedStringTable = new SharedStringTable(new SharedStringItem(new S.Text("Due")), new SharedStringItem(new S.Text("Amount")));
            var styles = workbook.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = new Stylesheet(
                new NumberingFormats(new S.NumberingFormat { NumberFormatId = 164, FormatCode = "yyyy-mm-dd hh:mm" }, new S.NumberingFormat { NumberFormatId = 165, FormatCode = "0.0" }),
                new CellFormats(new CellFormat { NumberFormatId = 0 }, new CellFormat { NumberFormatId = 14 }, new CellFormat { NumberFormatId = 164 }, new CellFormat { NumberFormatId = 165 }, new CellFormat()));
            var sheetPart = workbook.AddNewPart<WorksheetPart>();
            sheetPart.Worksheet = new Worksheet(new SheetData(
                new S.Row(Shared("A1", 0), Shared("C1", 1), Shared("D1", 7)) { RowIndex = 1 },
                new S.Row(Number("A2", "45292", 1), Number("C2", "12.5", 3), Number("XFF2", "9", 0)) { RowIndex = 2 },
                new S.Row(Number("A3", "45292.5", 2), Number("B3", "0.25", 2), new Cell { CellValue = new CellValue("x") }) { RowIndex = 3 },
                new S.Row(Number("A4", "9999999", 1), Number("B4", "7", 4), new Cell { CellReference = "AAAA4", CellValue = new CellValue("y") }) { RowIndex = 4 },
                new S.Row(new Cell { CellReference = "A5" }) { RowIndex = 5 }));
            var hiddenPart = workbook.AddNewPart<WorksheetPart>();
            hiddenPart.Worksheet = new Worksheet(new SheetData(new S.Row(InlineCell("A1", "secret plan")) { RowIndex = 1 }));
            workbook.Workbook.AppendChild(new Sheets(
                new Sheet { Id = workbook.GetIdOfPart(sheetPart), SheetId = 1, Name = "Invoices" },
                new Sheet { SheetId = 2, Name = "No part" },
                new Sheet { Id = workbook.GetIdOfPart(hiddenPart), SheetId = 3, Name = "Notes", State = SheetStateValues.Hidden }));
        });

        var text = (await new SpreadsheetDocumentParser().ParseAsync(new MemoryStream(bytes), "book.xlsx", Token)).Content;

        Assert.Contains("| Due |  | Amount |\n", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("| 2024-01-01 |  | 12.5 |", text, StringComparison.Ordinal);
        Assert.Contains("| 2024-01-01 12:00:00 | 06:00:00 | x |", text, StringComparison.Ordinal);
        Assert.Contains("| 9999999 | 7 | y |", text, StringComparison.Ordinal);
        Assert.DoesNotContain("| 9 |", text, StringComparison.Ordinal);
        Assert.DoesNotContain("No part", text, StringComparison.Ordinal);
        Assert.Contains("## Sheet: Notes (hidden)", text, StringComparison.Ordinal);
        Assert.Contains("secret plan", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Spreadsheet_WithoutSheets_IsEmpty()
    {
        var bytes = Package(stream =>
        {
            using var excel = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook);
            excel.AddWorkbookPart().Workbook = new Workbook();
        });

        var text = (await new SpreadsheetDocumentParser().ParseAsync(new MemoryStream(bytes), "empty.xlsx", Token)).Content;

        Assert.Equal(string.Empty, text.Trim());
    }

    [Theory]
    [InlineData("14", true)]
    [InlineData("yyyy-mm-dd", true)]
    [InlineData("\"day\"0", false)]
    [InlineData("0.00", false)]
    [InlineData(null, false)]
    public void Spreadsheet_IsDateCode_ReadsTheFormat(string? code, bool expected) =>
        Assert.Equal(expected, XlsxCells.IsDateCode(code is "14" ? "m/d/yyyy" : code));

    [Theory]
    [InlineData("A1", 0)]
    [InlineData("AB12", 27)]
    [InlineData("12", null)]
    [InlineData(null, null)]
    public void Spreadsheet_ColumnIndex_FromTheReference(string? reference, int? expected) =>
        Assert.Equal(expected, XlsxCells.ColumnIndex(reference));

    [Fact]
    public async Task Presentation_SlidesWithShapesAndNotes()
    {
        var bytes = Package(stream =>
        {
            using var pptx = PresentationDocument.Create(stream, PresentationDocumentType.Presentation);
            var presentation = pptx.AddPresentationPart();
            presentation.Presentation = new P.Presentation(new SlideIdList());
            var slide = presentation.AddNewPart<SlidePart>();
            slide.Slide = new Slide(new CommonSlideData(new ShapeTree(
                new P.Shape(
                    new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 2, Name = "Title 1" }, new P.NonVisualShapeDrawingProperties(), new ApplicationNonVisualDrawingProperties(new PlaceholderShape { Type = PlaceholderValues.Title })),
                    new P.ShapeProperties(),
                    new P.TextBody(new A.BodyProperties(), new A.Paragraph(new A.Run(new A.Text("Roadmap"))))))));
            var notes = slide.AddNewPart<NotesSlidePart>();
            notes.NotesSlide = new NotesSlide(new CommonSlideData(new ShapeTree(
                new P.Shape(
                    new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 2, Name = "Notes" }, new P.NonVisualShapeDrawingProperties(), new ApplicationNonVisualDrawingProperties(new PlaceholderShape { Type = PlaceholderValues.Body })),
                    new P.ShapeProperties(),
                    new P.TextBody(new A.BodyProperties(), new A.Paragraph(new A.Run(new A.Text("Mention the dates"))))))));
            presentation.Presentation.SlideIdList!.AppendChild(new SlideId { Id = 256, RelationshipId = presentation.GetIdOfPart(slide) });
        });

        var text = (await new PresentationDocumentParser().ParseAsync(new MemoryStream(bytes), "deck.pptx", Token)).Content;

        Assert.Contains("## Slide 1", text, StringComparison.Ordinal);
        Assert.Contains("[title \"Title 1\"]", text, StringComparison.Ordinal);
        Assert.Contains("Roadmap", text, StringComparison.Ordinal);
        Assert.Contains("Speaker notes:\nMention the dates", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Presentation_GroupsPicturesTablesAndPositions()
    {
        var bytes = Package(stream =>
        {
            using var pptx = PresentationDocument.Create(stream, PresentationDocumentType.Presentation);
            var presentation = pptx.AddPresentationPart();
            presentation.Presentation = new P.Presentation(new SlideIdList());
            var slide = presentation.AddNewPart<SlidePart>();
            var layout = slide.AddNewPart<SlideLayoutPart>();
            layout.SlideLayout = new SlideLayout(new CommonSlideData(new ShapeTree(
                TextShape("Layout title", new PlaceholderShape { Type = PlaceholderValues.Title }, Transform(new A.Transform2D(), 0, 0, 3_600_000, 720_000)),
                TextShape("Layout body", new PlaceholderShape { Index = 1 }, Transform(new A.Transform2D(), 360_000, 1_080_000, 7_200_000, 3_600_000)))));
            slide.Slide = new Slide(new CommonSlideData(new ShapeTree(
                TextShape("Title 1", new PlaceholderShape { Type = PlaceholderValues.Title }, null, "Plan"),
                TextShape("Content 2", new PlaceholderShape { Index = 1 }, null, "First point", "  "),
                TextShape("Footer 3", new PlaceholderShape { Index = 9 }, null),
                new P.GroupShape(TextShape("Box", null, Transform(new A.Transform2D(), 720_000, 720_000, 1_800_000, 360_000), "Inside the group")),
                new P.Picture(
                    new P.NonVisualPictureProperties(new P.NonVisualDrawingProperties { Id = 5, Name = "Logo", Description = "Company logo" }, new P.NonVisualPictureDrawingProperties(), new ApplicationNonVisualDrawingProperties()),
                    new P.BlipFill(),
                    new P.ShapeProperties(Transform(new A.Transform2D(), 0, 0, 360_000, 360_000))),
                new P.Picture(new P.NonVisualPictureProperties(new P.NonVisualDrawingProperties { Id = 6, Name = "Plain" }, new P.NonVisualPictureDrawingProperties(), new ApplicationNonVisualDrawingProperties()), new P.BlipFill(), new P.ShapeProperties()),
                new P.GraphicFrame(
                    new P.NonVisualGraphicFrameProperties(new P.NonVisualDrawingProperties { Id = 7, Name = "Prices" }, new P.NonVisualGraphicFrameDrawingProperties(), new ApplicationNonVisualDrawingProperties()),
                    Transform(new P.Transform(), 0, 3_600_000, 3_600_000, 720_000),
                    new A.Graphic(new A.GraphicData(new A.Table(
                        new A.TableRow(TableCell("Plan"), TableCell("Price")),
                        new A.TableRow(TableCell("Pro"), TableCell("10"))))
                    { Uri = "http://schemas.openxmlformats.org/drawingml/2006/table" })),
                new P.GraphicFrame(new P.NonVisualGraphicFrameProperties(new P.NonVisualDrawingProperties { Id = 8, Name = "Chart" }, new P.NonVisualGraphicFrameDrawingProperties(), new ApplicationNonVisualDrawingProperties()), new P.Transform(), new A.Graphic(new A.GraphicData { Uri = "chart" })))))
            { Show = false };
            var notes = slide.AddNewPart<NotesSlidePart>();
            notes.NotesSlide = new NotesSlide(new CommonSlideData(new ShapeTree(
                TextShape("Slide image", new PlaceholderShape { Type = PlaceholderValues.SlideImage }, null, "not a note"),
                TextShape("Loose text", null, null, "Keep it short"))));
            presentation.Presentation.SlideIdList!.Append(
                new SlideId { Id = 255 },
                new SlideId { Id = 256, RelationshipId = presentation.GetIdOfPart(slide) });
        });

        var text = (await new PresentationDocumentParser().ParseAsync(new MemoryStream(bytes), "deck.pptx", Token)).Content.ReplaceLineEndings("\n");

        Assert.Contains("## Slide 1 (hidden)", text, StringComparison.Ordinal);
        Assert.Contains("[title \"Title 1\" at 0.0, 0.0 cm, 10.0 × 2.0 cm]\nPlan", text, StringComparison.Ordinal);
        Assert.Contains("[body \"Content 2\" at 1.0, 3.0 cm, 20.0 × 10.0 cm]\nFirst point", text, StringComparison.Ordinal);
        Assert.Contains("[body \"Footer 3\"]", text, StringComparison.Ordinal);
        Assert.Contains("[shape \"Box\" at 2.0, 2.0 cm, 5.0 × 1.0 cm]\nInside the group", text, StringComparison.Ordinal);
        Assert.Contains("[Picture \"Logo\" at 0.0, 0.0 cm, 1.0 × 1.0 cm: Company logo]", text, StringComparison.Ordinal);
        Assert.Contains("[Picture \"Plain\"]", text, StringComparison.Ordinal);
        Assert.Contains("[Table \"Prices\" at 0.0, 10.0 cm, 10.0 × 2.0 cm]", text, StringComparison.Ordinal);
        Assert.Contains("| Pro | 10 |", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Chart", text, StringComparison.Ordinal);
        Assert.Contains("Speaker notes:\nKeep it short", text, StringComparison.Ordinal);
        Assert.DoesNotContain("not a note", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Word_ContentControlsTabsAndBreaks_AreRead()
    {
        var bytes = Package(stream =>
        {
            using var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document);
            word.AddMainDocumentPart().Document = new W.Document(new W.Body(
                Paragraph("Report", "Title"),
                new W.Paragraph(new W.Run(new W.Text(" "))),
                new W.SdtBlock(new W.SdtContentBlock(new W.Paragraph(new W.Run(new W.Text("Name"), new W.TabChar(), new W.Text("Ada"), new W.Break(), new W.Text("Line two"))))),
                new W.SdtBlock(),
                Paragraph("Odd style", "Heading9")));
        });

        var text = (await new WordDocumentParser().ParseAsync(new MemoryStream(bytes), "report.docx", Token)).Content.ReplaceLineEndings("\n");

        Assert.Contains("# Report", text, StringComparison.Ordinal);
        Assert.Contains("Name\tAda\nLine two", text, StringComparison.Ordinal);
        Assert.Contains("\nOdd style", text, StringComparison.Ordinal);
        Assert.DoesNotContain("#Odd", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Csv_QuotedFieldsAndSemicolons_BecomeATable()
    {
        var csv = "name;note\nAda;\"likes; semicolons\"\n\"Grace \"\"G\"\"\";ok\n";

        var text = (await new CsvDocumentParser().ParseAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(csv)), "people.csv", Token)).Content;

        Assert.Contains("| name | note |", text, StringComparison.Ordinal);
        Assert.Contains("| Ada | likes; semicolons |", text, StringComparison.Ordinal);
        Assert.Contains("| Grace \"G\" | ok |", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a,b;c", ',')]
    [InlineData("a;b;c", ';')]
    [InlineData("a\tb\tc", '\t')]
    [InlineData("\"a;b\",c", ',')]
    [InlineData("abc", ',')]
    public void Csv_DetectSeparator_CountsOutsideQuotes(string firstLine, char expected) =>
        Assert.Equal(expected, CsvDocumentParser.DetectSeparator(firstLine + "\n1,2"));

    // R9.3: the rows of a whole file are counted as Parse reads them, so a cut read can say how many it left.
    [Theory]
    [InlineData("")]
    [InlineData("a,b\n1,2\n3,4")]
    [InlineData("a,b\r\n1,2\r\n\r\n , \r\n3,4\r\n")]
    [InlineData("a\n\"two\nlines\"\n\"\"\n\" \"\nx\"y\n\"q\"\"q\"")]
    [InlineData("a\n\"never closed\n1\n2")]
    [InlineData(",,\n,\"\",\n1")]
    public void Csv_CountRows_IsWhatParseGives(string csv) =>
        Assert.Equal(CsvDocumentParser.Parse(csv, ',', int.MaxValue).Count, CsvDocumentParser.CountRows(csv, ','));

    [Fact]
    public async Task Tsv_UsesTabs()
    {
        var text = (await new CsvDocumentParser().ParseAsync(new MemoryStream("a\tb\n1\t2"u8.ToArray()), "data.tsv", Token)).Content;

        Assert.Contains("| a | b |", text, StringComparison.Ordinal);
        Assert.Contains("| 1 | 2 |", text, StringComparison.Ordinal);
    }

    private static W.Paragraph Paragraph(string text, string style) =>
        new(new W.ParagraphProperties(new ParagraphStyleId { Val = style }), new W.Run(new W.Text(text)));

    private static Cell InlineCell(string reference, string text) =>
        new() { CellReference = reference, DataType = CellValues.InlineString, InlineString = new InlineString(new S.Text(text)) };

    private static Cell Shared(string reference, int index) =>
        new() { CellReference = reference, DataType = CellValues.SharedString, CellValue = new CellValue(index.ToString(System.Globalization.CultureInfo.InvariantCulture)) };

    private static Cell Number(string reference, string value, uint style) =>
        new() { CellReference = reference, StyleIndex = style, CellValue = new CellValue(value) };

    private static T Transform<T>(T transform, long x, long y, long width, long height)
        where T : OpenXmlCompositeElement
    {
        transform.Append(new A.Offset { X = x, Y = y }, new A.Extents { Cx = width, Cy = height });
        return transform;
    }

    private static P.Shape TextShape(string name, PlaceholderShape? placeholder, A.Transform2D? transform, params string[] lines)
    {
        var properties = new ApplicationNonVisualDrawingProperties();
        if (placeholder is not null)
        {
            properties.Append(placeholder);
        }

        return new P.Shape(
            new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties { Id = 2, Name = name }, new P.NonVisualShapeDrawingProperties(), properties),
            transform is null ? new P.ShapeProperties() : new P.ShapeProperties(transform),
            new P.TextBody([new A.BodyProperties(), .. lines.Select(line => new A.Paragraph(new A.Run(new A.Text(line))))]));
    }

    private static A.TableCell TableCell(string text) =>
        new(new A.TextBody(new A.BodyProperties(), new A.Paragraph(new A.Run(new A.Text(text)))));

    private static byte[] Package(Action<Stream> write)
    {
        using var stream = new MemoryStream();
        write(stream);
        return stream.ToArray();
    }
}
