using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Presentations;
using C = DocumentFormat.OpenXml.Drawing.Charts;
using P = DocumentFormat.OpenXml.Presentation;

namespace NeuRail.Infrastructure.Tests.Presentations;

/// <summary>
/// The deck writer (R3.4, R3.19, DEC-095): a .pptx that Open XML validates, on named layouts, with native charts and their
/// workbook, tables, pictures cropped to fit, notes, one click per beat and each element's bounds; user templates checked.
/// </summary>
public sealed class OpenXmlDeckWriterTests
{
    // A 4 × 2 PNG header (the writer reads only the size).
    private static readonly byte[] WidePng = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 4, 0, 0, 0, 2, 8, 2, 0, 0, 0];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<DeckChartKind> Kinds => [DeckChartKind.Column, DeckChartKind.Bar, DeckChartKind.ClusteredBar, DeckChartKind.Line, DeckChartKind.Pie, DeckChartKind.Donut, DeckChartKind.Waterfall];

    [Fact]
    public async Task WriteAsync_BuiltInTemplate_IsValidWithEveryLayoutNamedAndNotes()
    {
        var slides = DeckLayouts.All.Select((layout, i) => new DeckSlidePlan(i + 1, layout, $"Slide {i + 1}", [Points("One", "Two")], $"Notes {i + 1}")).ToList();

        var (result, bytes) = await WriteAsync(new DeckPlan("Steering", slides));

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        var parts = document.PresentationPart!.SlideParts.ToList();
        Assert.Equal(12, parts.Count);
        Assert.Equal(DeckLayouts.All, result.Slides.Select(slide => slide.Layout));
        Assert.All(result.Slides, slide => Assert.False(slide.Closest));
        Assert.Equal(new DeckTheme(BuiltInTemplate.Accent, BuiltInTemplate.Font), result.Theme);
        Assert.Equal("Notes 3", Order(document)[2].NotesSlidePart!.NotesSlide!.InnerText);
        Assert.Equal("Steering", document.PackageProperties.Title);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task WriteAsync_EachChartKind_IsANativeChartWithItsWorkbook(DeckChartKind kind)
    {
        var element = new DeckPlanElement("chart1") { Block = new ChartBlock(Spec(kind == DeckChartKind.ClusteredBar ? 2 : 1, kind == DeckChartKind.Waterfall)), Chart = kind, Highlight = ["Q3"] };

        var (result, bytes) = await WriteAsync(new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.Chart, "Q3 beat target", [element], string.Empty)]));

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        var chart = Assert.Single(Order(document)[0].ChartParts);
        Assert.NotNull(chart.EmbeddedPackagePart);
        var space = chart.ChartSpace!;
        switch (kind)
        {
            case DeckChartKind.Bar:
                Assert.Equal(C.BarDirectionValues.Bar, space.Descendants<C.BarDirection>().Single().Val!.Value);
                break;
            case DeckChartKind.Donut:
                Assert.Single(space.Descendants<C.DoughnutChart>());
                break;
            case DeckChartKind.Waterfall:
                Assert.Equal(2, space.Descendants<C.BarChartSeries>().Count());
                Assert.Single(space.Descendants<C.BarChartSeries>().Last().Descendants<C.DataPoint>()); // the one step down is red
                break;
            case DeckChartKind.Column:
                Assert.Single(space.Descendants<C.DataPoint>()); // Q3 keeps the accent; the rest are grey
                break;
        }

        var bounds = result.Slides[0].Bounds["chart1"];
        Assert.InRange(bounds.X, 0.0, 0.2);
        Assert.InRange(bounds.W, 0.8, 1.0);
    }

    [Fact]
    public async Task WriteAsync_ChartAndPoints_PlacesTheChartLeftAndEachPointWithItsBounds()
    {
        var chart = new DeckPlanElement("chart1") { Block = new ChartBlock(Spec(1, false)) };

        var (result, _) = await WriteAsync(new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.ChartAndPoints, "t", [chart, Points("a", "b", "c")], string.Empty)]));

        var bounds = result.Slides[0].Bounds;
        Assert.True(bounds["chart1"].X < bounds["point1"].X);
        Assert.True(bounds["point1"].Y < bounds["point2"].Y);
        Assert.True(bounds["point3"].Y + bounds["point3"].H <= bounds["point1"].Y + 0.8);
        Assert.Contains("title", bounds.Keys);
    }

    [Fact]
    public async Task WriteAsync_TableWithTotals_IsANativeTableWithBoldTotal()
    {
        var table = new DeckPlanElement("table1") { Block = new TableBlock(string.Empty, ["Region", "Online", "Total"], [["West", "10", "10"], ["Total", "10", "10"]]), Chart = DeckChartKind.PivotTable };

        var (_, bytes) = await WriteAsync(new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.Table, "t", [table], string.Empty)]));

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        var rows = Order(document)[0].Slide!.Descendants<DocumentFormat.OpenXml.Drawing.TableRow>().ToList();
        Assert.Equal(3, rows.Count);
        Assert.True(rows[2].Descendants<DocumentFormat.OpenXml.Drawing.RunProperties>().All(run => run.Bold?.Value == true));
    }

    [Fact]
    public async Task WriteAsync_WidePictureInATallBox_IsCroppedNotStretchedAndTheLogoIsAdded()
    {
        var picture = new DeckPlanElement("warehouse") { Picture = new DeckPicture("image/png", WidePng) };
        var plan = new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.ImageAndPoints, "t", [picture, Points("a")], string.Empty) { PictureRight = true }])
        {
            Logo = new DeckPicture("image/png", WidePng),
        };

        var (result, bytes) = await WriteAsync(plan);

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        var pictures = Order(document)[0].Slide!.Descendants<P.Picture>().ToList();
        Assert.Equal(2, pictures.Count);
        var crop = pictures[0].BlipFill!.SourceRectangle!;
        Assert.True(crop.Left!.Value > 0 && crop.Left.Value == crop.Right!.Value);
        Assert.Null(pictures[1].BlipFill!.SourceRectangle); // the logo is scaled whole
        Assert.True(result.Slides[0].Bounds["warehouse"].X > result.Slides[0].Bounds["point1"].X);
    }

    [Fact]
    public async Task WriteAsync_BeatsOnPointsAndChart_AddOneClickEachInOrder()
    {
        var chart = new DeckPlanElement("chart1") { Block = new ChartBlock(Spec(1, false)) };
        var slide = new DeckSlidePlan(1, DeckLayouts.ChartAndPoints, "t", [chart, Points("a", "b")], "n") { Clicks = ["chart1", "point2", "chart1>Q3", "point1", "missing"] };

        var (_, bytes) = await WriteAsync(new DeckPlan("d", [slide]));

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        var timing = Order(document)[0].Slide!.Timing!;
        var clicks = timing.Descendants<P.CommonTimeNode>().Where(node => node.NodeType?.Value == P.TimeNodeValues.ClickEffect).ToList();
        Assert.Equal(3, clicks.Count);
        Assert.Equal(["1", "0"], timing.Descendants<P.ParagraphIndexRange>().Select(range => range.Start!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Single(timing.Descendants<P.BuildGraphics>());
    }

    [Fact]
    public async Task WriteAsync_NoBeats_HasNoTiming()
    {
        var (_, bytes) = await WriteAsync(new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.Bullets, "t", [Points("a")], string.Empty)]));

        using var document = Open(bytes);
        Assert.Null(Order(document)[0].Slide!.Timing);
        Assert.Null(Order(document)[0].NotesSlidePart);
    }

    [Fact]
    public async Task WriteAsync_UserTemplateWithOtherLayoutNames_UsesSynonymsAndSaysClosest()
    {
        var template = await TemplateAsync(names: ["Title Slide", "Title and Content", "Section Header"]);

        var (result, bytes) = await WriteAsync(new DeckPlan("d", [
            new DeckSlidePlan(1, DeckLayouts.Title, "t", [], string.Empty),
            new DeckSlidePlan(2, DeckLayouts.Bullets, "b", [Points("a")], string.Empty),
            new DeckSlidePlan(3, DeckLayouts.Diagram, "c", [Points("a")], string.Empty),
        ]), template);

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        Assert.Equal(["Title Slide", "Title and Content", "Title and Content"], result.Slides.Select(slide => slide.Layout));
        Assert.Equal([true, true, true], result.Slides.Select(slide => slide.Closest));
    }

    [Fact]
    public async Task WriteAsync_TemplateFile_BecomesAPresentationWithItsOwnSlidesRemoved()
    {
        var template = await TemplateAsync(names: [DeckLayouts.Bullets], template: true, slide: true);

        var (result, bytes) = await WriteAsync(new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.Bullets, "b", [Points("a")], "n")]), template);

        using var document = Open(bytes);
        Assert.Equal(PresentationDocumentType.Presentation, document.DocumentType);
        Assert.Single(document.PresentationPart!.SlideParts);
        Assert.False(result.Slides[0].Closest);
        Assert.NotNull(Order(document)[0].NotesSlidePart); // a notes master was added
    }

    [Fact]
    public async Task WriteAsync_TemplateWithExternalLinks_DropsThem()
    {
        var template = await TemplateAsync(names: [DeckLayouts.Bullets], external: true);

        var (_, bytes) = await WriteAsync(new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.Bullets, "b", [Points("a")], string.Empty)]), template);

        using var document = Open(bytes);
        var master = document.PresentationPart!.SlideMasterParts.Single();
        Assert.Empty(master.ExternalRelationships);
        Assert.DoesNotContain(master.HyperlinkRelationships, link => link.Uri.Scheme == "file");
        Assert.Contains(master.HyperlinkRelationships, link => link.Uri.Scheme == "https");
    }

    [Fact]
    public async Task WriteAsync_NotAPackage_IsRefused()
    {
        var error = await Assert.ThrowsAsync<WidgetException>(() => WriteAsync(new DeckPlan("d", []), new MemoryStream([1, 2, 3])));

        Assert.Contains("isn't a PowerPoint file", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteAsync_ZipThatUnpacksTooLarge_IsRefused()
    {
        using var bomb = new MemoryStream();
        using (var zip = new ZipArchive(bomb, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using var entry = await zip.CreateEntry("ppt/media/big.bin", CompressionLevel.SmallestSize).OpenAsync(Token);
            var zeros = new byte[1024 * 1024];
            for (var i = 0; i < 600; i++)
            {
                await entry.WriteAsync(zeros, Token);
            }
        }

        bomb.Position = 0;
        var error = await Assert.ThrowsAsync<WidgetException>(() => WriteAsync(new DeckPlan("d", []), bomb));

        Assert.Contains("unpacks to more", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteAsync_LogoOnEverySlide_IsStoredOnce()
    {
        var slides = Enumerable.Range(1, 3).Select(n => new DeckSlidePlan(n, DeckLayouts.Bullets, $"t{n}", [Points("a")], string.Empty)).ToList();

        var (_, bytes) = await WriteAsync(new DeckPlan("d", slides) { Logo = new DeckPicture("image/png", WidePng) });

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        Assert.All(document.PresentationPart!.SlideParts, slide => Assert.Single(slide.ImageParts));
        Assert.Single(document.PresentationPart.SlideParts.SelectMany(slide => slide.ImageParts).Distinct());
    }

    [Fact]
    public async Task WriteAsync_VbaInAPlainPresentation_IsRefused()
    {
        using var stream = new MemoryStream();
        using (var document = PresentationDocument.Create(stream, PresentationDocumentType.Presentation))
        {
            var part = document.AddPresentationPart();
            part.Presentation = new P.Presentation();
            using var vba = new MemoryStream([1, 2, 3]);
            part.AddNewPart<VbaProjectPart>().FeedData(vba);
        }

        stream.Position = 0;
        var error = await Assert.ThrowsAsync<WidgetException>(() => WriteAsync(new DeckPlan("d", []), stream));

        Assert.Contains("macros", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteAsync_MacroTemplate_IsRefused()
    {
        using var stream = new MemoryStream();
        using (var document = PresentationDocument.Create(stream, PresentationDocumentType.MacroEnabledPresentation))
        {
            document.AddPresentationPart().Presentation = new P.Presentation();
        }

        stream.Position = 0;
        var error = await Assert.ThrowsAsync<WidgetException>(() => WriteAsync(new DeckPlan("d", []), stream));

        Assert.Contains("macros", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400, 200, 0.5, 0.5)]
    [InlineData(200, 400, 0.5, 0.5)]
    [InlineData(100, 100, 1.0, 1.0)]
    public void Crop_KeepsThePicturesShape(int width, int height, double boxWidth, double boxHeight)
    {
        var box = new Box(0, 0, (long)(boxWidth * 1_000_000), (long)(boxHeight * 1_000_000));

        var (left, top, right, bottom) = DeckGeometry.Crop(width, height, box);

        var keptWidth = width * (1 - ((left + right) / 100000.0));
        var keptHeight = height * (1 - ((top + bottom) / 100000.0));
        Assert.Equal((double)box.W / box.H, keptWidth / keptHeight, 2);
    }

    [Fact]
    public void ImageSize_ReadsPngAndJpegHeaders()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0, 0xFF, 0xC0, 0, 11, 8, 0, 30, 0, 40, 3, 0, 0, 0];

        Assert.Equal((4, 2), ImageSize.Read(WidePng));
        Assert.Equal((40, 30), ImageSize.Read(jpeg));
        Assert.Null(ImageSize.Read([1, 2, 3]));
    }

    [Fact]
    public async Task WriteAsync_UserTemplate_TakesItsThemeAndMasterAndDropsItsSlides()
    {
        var logo = new DeckPicture("image/png", WidePng);
        using var template = await CorporateTemplateAsync();

        var (result, bytes) = await WriteAsync(
            new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.Bullets, "b", [Points("a")], "n"), new DeckSlidePlan(2, "Fancy layout nobody has", "c", [], string.Empty)]) { Logo = logo },
            template);

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        Assert.Equal(new DeckTheme("#C00000", "Arial"), result.Theme);
        Assert.Equal(2, document.PresentationPart!.SlideParts.Count()); // the template's own slides are gone
        Assert.DoesNotContain(Order(document)[0].Slide!.Descendants<P.Picture>(), picture => picture.NonVisualPictureProperties?.NonVisualDrawingProperties?.Name?.Value == "logo"); // the master has one
        Assert.True(result.Slides[1].Closest);
        Assert.InRange(result.Slides[0].Bounds["title"].W, 0.5, 1.0);
    }

    [Fact]
    public async Task WriteAsync_ParagraphLongTableAndUnknownPicture_AreWritten()
    {
        var rows = Enumerable.Range(1, 12).Select(i => (IReadOnlyList<string>)[i == 3 ? "West" : $"Row {i}", i.ToString(System.Globalization.CultureInfo.InvariantCulture)]).ToList();
        var table = new DeckPlanElement("table1") { Block = new TableBlock(string.Empty, ["Region", "Orders", "Extra"], rows), Highlight = ["West"] };
        var text = new DeckPlanElement("text1") { Block = new ParagraphBlock([new TextRun("A paragraph")]) };
        var picture = new DeckPlanElement("odd") { Picture = new DeckPicture("image/jpeg", new byte[] { 0xFF, 0xD8, 0, 0, 0, 0 }) };

        var (_, bytes) = await WriteAsync(new DeckPlan("d", [new DeckSlidePlan(1, DeckLayouts.Table, "t", [table, text, picture], string.Empty)]));

        using var document = Open(bytes);
        Assert.Equal(string.Empty, Errors(document));
        var slide = Order(document)[0].Slide!;
        var highlighted = slide.Descendants<DocumentFormat.OpenXml.Drawing.TableRow>().ElementAt(3);
        Assert.All(highlighted.Descendants<DocumentFormat.OpenXml.Drawing.RunProperties>(), run => Assert.True(run.Bold?.Value));
        Assert.Contains("A paragraph", slide.InnerText, StringComparison.Ordinal);
        Assert.Empty(slide.Descendants<DocumentFormat.OpenXml.Drawing.SourceRectangle>());
    }

    [Theory]
    [InlineData(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })] // zero size
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 1, 0, 0, 0, 0, 0, 0 })] // a segment length under 2
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0, 0, 0, 0, 3, 0 })] // a frame of zero size
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF })] // too short
    public void ImageSize_UnreadableHeaders_AreNull(byte[] bytes) => Assert.Null(ImageSize.Read(bytes));

    [Fact]
    public void ImageSize_JpegWithPaddingAndRestartMarkers_FindsTheFrame()
    {
        byte[] jpeg = [0xFF, 0xD8, 0x00, 0xFF, 0xD0, 0xFF, 0x01, 0xFF, 0xE1, 0, 2, 0xFF, 0xC2, 0, 11, 8, 0, 20, 0, 10, 3, 0, 0, 0];

        Assert.Equal((10, 20), ImageSize.Read(jpeg));
    }

    // A .pptx with slides of its own, a dark red accent, Arial, no slide size and a picture on its master.
    private static async Task<MemoryStream> CorporateTemplateAsync()
    {
        var (_, deck) = await WriteAsync(new DeckPlan("old", [new DeckSlidePlan(1, DeckLayouts.Bullets, "old", [Points("x")], "old notes")]));
        var stream = new MemoryStream();
        stream.Write(deck);
        using (var document = PresentationDocument.Open(stream, true))
        {
            var part = document.PresentationPart!;
            part.Presentation!.SlideSize = null; // the built-in size then
            var master = part.SlideMasterParts.First();
            var scheme = master.ThemePart!.Theme!.ThemeElements!;
            scheme.ColorScheme!.Accent1Color = new DocumentFormat.OpenXml.Drawing.Accent1Color(new DocumentFormat.OpenXml.Drawing.RgbColorModelHex { Val = "C00000" });
            scheme.FontScheme!.MinorFont!.LatinFont!.Typeface = "Arial";
            master.SlideMaster!.CommonSlideData!.ShapeTree!.Append(new P.Picture(
                new P.NonVisualPictureProperties(new P.NonVisualDrawingProperties { Id = 99, Name = "Brand" }, new P.NonVisualPictureDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()),
                new P.BlipFill(new DocumentFormat.OpenXml.Drawing.Blip(), new DocumentFormat.OpenXml.Drawing.Stretch(new DocumentFormat.OpenXml.Drawing.FillRectangle())),
                new P.ShapeProperties()));
        }

        stream.Position = 0;
        return stream;
    }

    private static async Task<(DeckWriteResult Result, byte[] Bytes)> WriteAsync(DeckPlan plan, Stream? template = null)
    {
        using var output = new MemoryStream();
        var result = await new OpenXmlDeckWriter().WriteAsync(plan, template, output, Token);
        return (result, output.ToArray());
    }

    private static PresentationDocument Open(byte[] bytes) => PresentationDocument.Open(new MemoryStream(bytes), false);

    private static string Errors(PresentationDocument document) =>
        string.Join("\n", new OpenXmlValidator().Validate(document, Token).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}"));

    // Slides in show order.
    private static List<SlidePart> Order(PresentationDocument document)
    {
        var part = document.PresentationPart!;
        return [.. part.Presentation!.SlideIdList!.Elements<P.SlideId>().Select(id => (SlidePart)part.GetPartById(id.RelationshipId!.Value!))];
    }

    private static DeckPlanElement Points(params string[] items) =>
        new("point1") { Block = new ListBlock(false, [.. items.Select(item => (IReadOnlyList<TextRun>)[new TextRun(item)])]) };

    private static ChartSpec Spec(int series, bool waterfall) => new(
        ChartKind.Bar, string.Empty, "Quarter", string.Empty, ["Q1", "Q2", "Q3", "Q4"],
        [.. Enumerable.Range(0, series).Select(i => new ChartSeries($"S{i}", waterfall ? [100m, 20m, -15m, 30m] : [1m + i, 2m, 3m, 4m]))]);

    // A user template: the built-in one with its layouts renamed, as a .potx when asked, with a slide or external links.
    private static async Task<MemoryStream> TemplateAsync(string[] names, bool template = false, bool slide = false, bool external = false)
    {
        var stream = new MemoryStream();
        BuiltInTemplate.Write(stream);
        stream.Position = 0;
        using (var document = PresentationDocument.Open(stream, true))
        {
            var master = document.PresentationPart!.SlideMasterParts.Single();
            var layouts = master.SlideLayoutParts.ToList();
            for (var i = 0; i < layouts.Count; i++)
            {
                if (i < names.Length)
                {
                    layouts[i].SlideLayout!.CommonSlideData!.Name = names[i];
                }
                else
                {
                    layouts[i].SlideLayout!.CommonSlideData!.Name = $"Other {i}";
                }
            }

            if (slide)
            {
                // A sample slide in the template is not kept.
                var sample = document.PresentationPart.AddNewPart<SlidePart>();
                sample.Slide = new P.Slide(new P.CommonSlideData(new P.ShapeTree(new P.NonVisualGroupShapeProperties(new P.NonVisualDrawingProperties { Id = 1, Name = string.Empty }, new P.NonVisualGroupShapeDrawingProperties(), new P.ApplicationNonVisualDrawingProperties()), new P.GroupShapeProperties())));
                sample.AddPart(layouts[0]);
                document.PresentationPart.Presentation!.SlideIdList = new P.SlideIdList(new P.SlideId { Id = 256, RelationshipId = document.PresentationPart.GetIdOfPart(sample) });
                document.PresentationPart.Presentation.NotesMasterIdList?.Remove();
                document.PresentationPart.DeletePart(document.PresentationPart.NotesMasterPart!);
            }

            if (external)
            {
                master.AddExternalRelationship("http://schemas.openxmlformats.org/officeDocument/2006/relationships/image", new Uri("https://example.test/track.png"));
                master.AddHyperlinkRelationship(new Uri("file:///C:/secret.txt"), true);
                master.AddHyperlinkRelationship(new Uri("https://example.test/"), true);
            }

            if (template)
            {
                document.ChangeDocumentType(PresentationDocumentType.Template);
            }
        }

        var copy = new MemoryStream(stream.ToArray());
        await stream.DisposeAsync();
        return copy;
    }
}
