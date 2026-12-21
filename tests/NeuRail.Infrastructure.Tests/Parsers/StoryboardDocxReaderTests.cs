using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using NeuRail.Core.Storyboards;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Parsers;
using A = DocumentFormat.OpenXml.Drawing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;
using WP = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace NeuRail.Infrastructure.Tests.Parsers;

/// <summary>A Word storyboard read as lines (DEC-085): list items as bullets, captions skipped, pictures kept with their short name.</summary>
public sealed class StoryboardDocxReaderTests
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadAsync_Storyboard_ReadsLinesBulletsTablesAndCaptionedPictures()
    {
        var bytes = Docx((main, body) =>
        {
            body.Append(Paragraph("PRESENTATION"), Paragraph("SLIDE 1 – Revenue"), Paragraph("CONTENT:"));
            body.Append(Listed("Every quarter grew", 0), Listed("Q3 best", 1));
            body.Append(new W.Paragraph(new W.Run(new W.Text("KEY MESSAGE:"), new W.TabChar(), new W.Text("Up")), new W.Run(new W.Break(), new W.Text("and to the right"))));
            body.Append(new W.Paragraph(new W.Run(Drawing(main, "image/png", description: "warehouse"))), Caption("Figure 1: the old warehouse"));
            body.Append(new W.Paragraph(new W.Run(Drawing(main, "image/jpeg", description: null))), Caption("integration"));
            body.Append(new W.Paragraph(new W.Run(Drawing(main, "image/gif", description: "skipped"))));
            body.Append(new W.Table(new W.TableRow(new W.TableCell(Paragraph("NOTES:")), new W.TableCell(Paragraph("SAY: Hello.")))));
            body.Append(new W.Paragraph());
        });

        var file = await new StoryboardDocxReader().ReadAsync(new MemoryStream(bytes), "board.docx", Token);

        Assert.Equal(
            "PRESENTATION\nSLIDE 1 – Revenue\nCONTENT:\n- Every quarter grew\n  - Q3 best\nKEY MESSAGE: Up\nand to the right\nNOTES:\nSAY: Hello.",
            file.Text);
        Assert.Equal([("warehouse", "image/png", 7), ("integration", "image/jpeg", 7)], file.Pictures.Select(picture => (picture.Caption, picture.MediaType, picture.Line)));
        Assert.Equal(Png, file.Pictures[0].Content);
        var slide = Assert.Single(StoryboardParser.Parse(file.Text).Document.Slides);
        Assert.Equal(["Every quarter grew", "Q3 best"], slide.Content.Select(line => line.Text));
    }

    [Fact]
    public async Task ReadAsync_HiddenTextAndAReusedPicture_SkipsTheTextAndReadsThePictureOnce()
    {
        var bytes = Docx((main, body) =>
        {
            var drawing = Drawing(main, "image/png", description: "logo");
            body.Append(new W.Paragraph(new W.Run(new W.Text("SOURCES"))), new W.Paragraph(new W.Run(new W.RunProperties(new W.Vanish()), new W.Text("Secret = payroll.xlsx"))));
            body.Append(new W.Paragraph(new W.Run(new W.RunProperties(new W.Vanish { Val = false }), new W.Text("Sales = sales.xlsx"))));
            body.Append(new W.Paragraph(new W.Run(drawing)), new W.Paragraph(new W.Run((W.Drawing)drawing.CloneNode(true))));
        });

        var file = await new StoryboardDocxReader().ReadAsync(new MemoryStream(bytes), "board.docx", Token);

        Assert.Equal("SOURCES\nSales = sales.xlsx", file.Text);
        Assert.Equal(2, file.Pictures.Count);
        Assert.True(file.Pictures[0].Content.Equals(file.Pictures[1].Content)); // one copy, shared
    }

    [Fact]
    public async Task ReadAsync_LongCaption_IsCutToFortyCharacters()
    {
        var bytes = Docx((main, body) => body.Append(new W.Paragraph(new W.Run(Drawing(main, "image/png", description: new string('c', 60))))));

        var file = await new StoryboardDocxReader().ReadAsync(new MemoryStream(bytes), "board.docx", Token);

        Assert.Equal(40, Assert.Single(file.Pictures).Caption.Length);
        Assert.Equal(1, file.Pictures[0].Line);
    }

    [Fact]
    public async Task ReadAsync_NotWord_Fails() =>
        await Assert.ThrowsAsync<WidgetException>(() => new StoryboardDocxReader().ReadAsync(new MemoryStream("not a zip"u8.ToArray()), "board.docx", Token));

    [Fact]
    public void Extensions_AreDocx() => Assert.Equal([".docx"], new StoryboardDocxReader().Extensions);

    private static W.Paragraph Paragraph(string text) => new(new W.Run(new W.Text(text)));

    private static W.Paragraph Caption(string text) =>
        new(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Caption" }), new W.Run(new W.Text(text)));

    private static W.Paragraph Listed(string text, int level) =>
        new(new W.ParagraphProperties(new W.NumberingProperties(new W.NumberingLevelReference { Val = level }, new W.NumberingId { Val = 1 })), new W.Run(new W.Text(text)));

    private static W.Drawing Drawing(MainDocumentPart main, string type, string? description)
    {
        var image = main.AddImagePart(type);
        using (var stream = new MemoryStream(Png))
        {
            image.FeedData(stream);
        }

        var id = main.GetIdOfPart(image);
        var number = (uint)main.ImageParts.Count();
        return new W.Drawing(new WP.Inline(
            new WP.Extent { Cx = 9525, Cy = 9525 },
            new WP.DocProperties { Id = number, Name = $"Picture {number}", Description = description },
            new A.Graphic(new A.GraphicData(new PIC.Picture(
                new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = number, Name = "p" }, new PIC.NonVisualPictureDrawingProperties()),
                new PIC.BlipFill(new A.Blip { Embed = id }, new A.Stretch(new A.FillRectangle())),
                new PIC.ShapeProperties()))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })));
    }

    private static byte[] Docx(Action<MainDocumentPart, W.Body> build)
    {
        using var output = new MemoryStream();
        using (var word = WordprocessingDocument.Create(output, WordprocessingDocumentType.Document))
        {
            var main = word.AddMainDocumentPart();
            var body = new W.Body();
            main.Document = new W.Document(body);
            build(main, body);
            main.Document.Save();
        }

        return output.ToArray();
    }
}
