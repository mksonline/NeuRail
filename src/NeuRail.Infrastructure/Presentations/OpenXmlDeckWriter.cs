using System.Globalization;
using System.Security;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.Infrastructure.Documents;
using NeuRail.Infrastructure.Parsers;
using P = DocumentFormat.OpenXml.Presentation;

namespace NeuRail.Infrastructure.Presentations;

/// <summary>
/// Writes a <see cref="DeckPlan"/> as a .pptx with Open XML (R3.4, R3.19, DEC-095): slides on the template's layouts by
/// name (synonyms, then the closest), native charts with their data in an embedded workbook (<see cref="NativeChartWriter"/>),
/// native tables, pictures cropped to fit, a logo, speaker notes and one click per beat. A user template is checked first:
/// macros are refused, external links dropped and the package limits apply.
/// </summary>
public sealed class OpenXmlDeckWriter : IDeckWriter
{
    /// <summary>The largest template, in bytes.</summary>
    public const int MaxTemplateBytes = 64 * 1024 * 1024;

    private const string Pns = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string Ans = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string Rns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Cns = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private static readonly Dictionary<string, string[]> Synonyms = new(StringComparer.Ordinal)
    {
        [DeckLayouts.Title] = ["title slide", "title"],
        [DeckLayouts.Agenda] = ["agenda", "title and content", "content"],
        [DeckLayouts.Bullets] = ["title and content", "content", "bullets", "text"],
        [DeckLayouts.Chart] = ["title only", "chart", "title and content"],
        [DeckLayouts.ChartAndPoints] = ["two content", "comparison", "title and content"],
        [DeckLayouts.TwoCharts] = ["two content", "comparison", "title only"],
        [DeckLayouts.Table] = ["title only", "table", "title and content"],
        [DeckLayouts.Image] = ["picture", "title only", "blank"],
        [DeckLayouts.ImageAndPoints] = ["picture with caption", "two content", "title and content"],
        [DeckLayouts.Diagram] = ["title only", "diagram", "blank"],
        [DeckLayouts.Section] = ["section header", "section"],
        [DeckLayouts.Closing] = ["closing", "end", "title slide"],
    };

    /// <inheritdoc />
    public async Task<DeckWriteResult> WriteAsync(DeckPlan plan, Stream? template, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(output);
        using var buffer = new MemoryStream();
        if (template is null)
        {
            BuiltInTemplate.Write(buffer);
        }
        else
        {
            await CopyTemplateAsync(template, buffer, cancellationToken).ConfigureAwait(false);
        }

        buffer.Position = 0;
        DeckWriteResult result;
        try
        {
            using (var document = PresentationDocument.Open(buffer, true, OfficePackage.Settings))
            {
                result = await WriteSlidesAsync(document, plan, template is not null, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (template is not null && exception is not (OperationCanceledException or WidgetException or OutOfMemoryException))
        {
            throw new WidgetException("The template isn't a PowerPoint file NeuRail can use.", "Open it in PowerPoint, save it again as .potx or .pptx, and run again.", exception);
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static async Task CopyTemplateAsync(Stream template, MemoryStream buffer, CancellationToken cancellationToken)
    {
        var chunk = new byte[81920];
        int read;
        while ((read = await template.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxTemplateBytes)
            {
                throw new WidgetException($"The template is larger than {MaxTemplateBytes / (1024 * 1024)} MB.", "Remove large pictures from it, or use the built-in template.");
            }
        }

        buffer.Position = 0;
        try
        {
            OfficePackage.CheckZip(buffer, "template");
        }
        catch (InvalidDataException exception)
        {
            throw new WidgetException("The template isn't a PowerPoint file.", "Pick a .potx or .pptx saved by PowerPoint.", exception);
        }
    }

    private static async Task<DeckWriteResult> WriteSlidesAsync(PresentationDocument document, DeckPlan plan, bool userTemplate, CancellationToken cancellationToken)
    {
        if (document.DocumentType == PresentationDocumentType.Template)
        {
            document.ChangeDocumentType(PresentationDocumentType.Presentation);
        }
        else if (document.DocumentType is not PresentationDocumentType.Presentation)
        {
            throw new WidgetException("The template has macros; NeuRail doesn't use macro-enabled templates.", "Save it as a .potx or .pptx without macros.");
        }

        var presentationPart = document.PresentationPart ?? throw new WidgetException("The template has no presentation in it.", "Pick a .potx or .pptx saved by PowerPoint.");
        if (userTemplate)
        {
            TemplateSanitizer.Clean(document);
        }

        var presentation = presentationPart.Presentation ?? throw new WidgetException("The template has no presentation in it.", "Pick a .potx or .pptx saved by PowerPoint.");
        var master = presentationPart.SlideMasterParts.FirstOrDefault() ?? throw new WidgetException("The template has no slide master.", "Pick a .potx or .pptx saved by PowerPoint.");
        var width = (long?)presentation.SlideSize?.Cx?.Value ?? BuiltInTemplate.Width;
        var height = (long?)presentation.SlideSize?.Cy?.Value ?? BuiltInTemplate.Height;
        RemoveSlides(presentationPart, presentation);
        var notesMaster = presentationPart.NotesMasterPart ?? BuiltInTemplate.AddNotesMaster(presentationPart, presentation);
        var layouts = master.SlideLayoutParts.Select(part => (Part: part, Name: part.SlideLayout?.CommonSlideData?.Name?.Value ?? string.Empty)).ToList();
        var theme = Theme(master);
        var masterHasPicture = master.SlideMaster?.CommonSlideData?.ShapeTree?.Elements<P.Picture>().Any() == true;
        var slideIds = presentation.SlideIdList ??= new P.SlideIdList();
        var results = new List<DeckSlideResult>();
        uint id = 256;
        var relationship = 0;
        var images = new Dictionary<DeckPicture, ImagePart>();
        foreach (var slide in plan.Slides)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (layout, layoutName, closest) = FindLayout(layouts, slide.Layout);
            var slidePart = presentationPart.AddNewPart<SlidePart>($"rIdS{++relationship}");
            slidePart.AddPart(layout, "rId1");
            var titleBox = PlaceholderBox(layout, master, "title", "ctrTitle") ?? (Centred(slide.Layout) ? DeckGeometry.CentreTitle : DeckGeometry.TitleBox);
            var bodyBox = PlaceholderBox(layout, master, "body", "obj", "subTitle") is { } placeholder && !Centred(slide.Layout) && placeholder.Y > titleBox.Y ? placeholder : Body(titleBox, width, height, Centred(slide.Layout));
            var boxes = DeckGeometry.Place(slide.Layout, bodyBox, slide.Elements, slide.PictureRight);
            var shapes = new StringBuilder();
            var shapeIds = new Dictionary<string, (int Id, ShapeKind Kind)>(StringComparer.Ordinal);
            var next = 2;
            shapes.Append(TitleShape(next++, slide.Title, titleBox, Centred(slide.Layout)));
            var bounds = new Dictionary<string, DeckBounds>(StringComparer.Ordinal) { ["title"] = titleBox.Fraction(width, height) };
            foreach (var element in slide.Elements)
            {
                var box = boxes[element.Id];
                bounds[element.Id] = box.Fraction(width, height);
                var shapeId = next++;
                shapeIds[element.Id] = (shapeId, element switch { { Picture: not null } => ShapeKind.Picture, { Block: ChartBlock or TableBlock } => ShapeKind.Graphic, _ => ShapeKind.Text });
                switch (element)
                {
                    case { Picture: { } picture }:
                        shapes.Append(Picture(slidePart, images, shapeId, element.Id, picture, box));
                        break;
                    case { Block: ChartBlock chart }:
                        shapes.Append(await ChartAsync(slidePart, shapeId, element, chart.Spec, box, theme.Accent, cancellationToken).ConfigureAwait(false));
                        break;
                    case { Block: TableBlock table }:
                        shapes.Append(Table(shapeId, element, table, box));
                        break;
                    case { Block: ListBlock list }:
                        shapes.Append(Bullets(shapeId, element.Id, list, box, Centred(slide.Layout)));
                        AddPointBounds(bounds, element.Id, list, box, width, height);
                        break;
                    case { Block: ParagraphBlock paragraph }:
                        shapes.Append(Bullets(shapeId, element.Id, new ListBlock(false, [paragraph.Runs]), box, Centred(slide.Layout)));
                        break;
                }
            }

            if (plan.Logo is { } logo && !masterHasPicture && slide.Layout is not (DeckLayouts.Title or DeckLayouts.Closing or DeckLayouts.Section))
            {
                shapes.Append(Picture(slidePart, images, next++, "logo", logo, DeckGeometry.Logo(width, height), fit: true));
            }

            var timing = DeckAnimations.Timing(slide.Clicks, shapeIds);
            Feed(slidePart, $"""
                <p:sld xmlns:a="{Ans}" xmlns:r="{Rns}" xmlns:p="{Pns}">
                  <p:cSld><p:spTree>
                    <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                    <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
                    {shapes}
                  </p:spTree></p:cSld>
                  <p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>{timing}
                </p:sld>
                """);
            if (slide.Notes.Length > 0)
            {
                AddNotes(slidePart, notesMaster, slide.Notes);
            }

            slideIds.Append(new P.SlideId { Id = id++, RelationshipId = presentationPart.GetIdOfPart(slidePart) });
            results.Add(new DeckSlideResult(slide.Number, layoutName, bounds) { Closest = closest });
        }

        document.PackageProperties.Title = plan.Title;
        document.PackageProperties.Creator = "NeuRail";
        presentation.Save();
        return new DeckWriteResult(theme, results);
    }

    private static bool Centred(string layout) => layout is DeckLayouts.Title or DeckLayouts.Section or DeckLayouts.Closing;

    private static Box Body(Box title, long width, long height, bool centred) =>
        centred ? new Box(title.X, title.Bottom + 182880, title.W, Math.Max(914400, height - title.Bottom - 914400))
        : new Box(DeckGeometry.Margin, title.Bottom + 274320, width - (2 * DeckGeometry.Margin), Math.Max(914400, height - title.Bottom - 274320 - 640080));

    private static void RemoveSlides(PresentationPart part, P.Presentation presentation)
    {
        foreach (var slide in part.SlideParts.ToList())
        {
            part.DeletePart(slide);
        }

        presentation.SlideIdList?.RemoveAllChildren();
    }

    // The layout by name (case and spacing ignored), then by synonym, then one with a title, then the first.
    internal static (SlideLayoutPart Part, string Name, bool Closest) FindLayout(IReadOnlyList<(SlideLayoutPart Part, string Name)> layouts, string wanted)
    {
        static string Key(string text) => string.Join(' ', text.ToLowerInvariant().Replace("&", "+", StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (layouts.FirstOrDefault(layout => Key(layout.Name) == Key(wanted)) is { Part: not null } exact)
        {
            return (exact.Part, exact.Name, false);
        }

        foreach (var synonym in Synonyms.GetValueOrDefault(DeckLayouts.All.FirstOrDefault(name => Key(name) == Key(wanted)) ?? string.Empty) ?? [])
        {
            if (layouts.FirstOrDefault(layout => Key(layout.Name) == synonym) is { Part: not null } similar)
            {
                return (similar.Part, similar.Name, true);
            }
        }

        var titled = layouts.FirstOrDefault(layout => layout.Part.SlideLayout?.Descendants<P.PlaceholderShape>().Any(ph => ph.Type?.Value == P.PlaceholderValues.Title) == true);
        var fallback = titled.Part is not null ? titled : layouts[0];
        return (fallback.Part, fallback.Name, true);
    }

    // A placeholder's box on the layout, else on the master.
    private static Box? PlaceholderBox(SlideLayoutPart layout, SlideMasterPart master, params string[] types)
    {
        foreach (var tree in new OpenXmlElement?[] { layout.SlideLayout?.CommonSlideData?.ShapeTree, master.SlideMaster?.CommonSlideData?.ShapeTree })
        {
            var shape = tree?.Elements<P.Shape>().FirstOrDefault(sp => sp.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape is { } ph
                && types.Contains(ph.Type?.HasValue == true ? ph.Type.InnerText : "obj"));
            if (shape?.ShapeProperties?.Transform2D is { Offset: { } offset, Extents: { } extents } && extents.Cx?.Value > 0 && extents.Cy?.Value > 0)
            {
                return new Box(offset.X?.Value ?? 0, offset.Y?.Value ?? 0, extents.Cx.Value, extents.Cy.Value);
            }
        }

        return null;
    }

    private static DeckTheme Theme(SlideMasterPart master)
    {
        var scheme = master.ThemePart?.Theme?.ThemeElements;
        var accent = scheme?.ColorScheme?.Accent1Color?.RgbColorModelHex?.Val?.Value;
        var font = scheme?.FontScheme?.MinorFont?.LatinFont?.Typeface?.Value;
        return new DeckTheme(accent is { Length: 6 } ? "#" + accent.ToUpperInvariant() : BuiltInTemplate.Accent, font is { Length: > 0 } ? font : BuiltInTemplate.Font);
    }

    private static string TitleShape(int id, string title, Box box, bool centred) => $"""
        <p:sp><p:nvSpPr><p:cNvPr id="{id}" name="Title"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph type="{(centred ? "ctrTitle" : "title")}"/></p:nvPr></p:nvSpPr><p:spPr>{Transform(box)}</p:spPr><p:txBody><a:bodyPr/><a:lstStyle/><a:p>{Run(title)}</a:p></p:txBody></p:sp>
        """;

    private static string Bullets(int id, string name, ListBlock list, Box box, bool centred)
    {
        var paragraphs = new StringBuilder();
        foreach (var item in list.Items)
        {
            var text = string.Concat(item.Select(run => run.Text));
            paragraphs.Append(centred
                ? $"<a:p><a:pPr marL=\"0\" indent=\"0\" algn=\"ctr\"><a:buNone/></a:pPr>{Run(text, 2000)}</a:p>"
                : $"<a:p><a:pPr marL=\"285750\" indent=\"-285750\"><a:spcBef><a:spcPts val=\"1200\"/></a:spcBef><a:buFont typeface=\"Arial\"/><a:buChar char=\"•\"/></a:pPr>{Run(text, 2000)}</a:p>");
        }

        return $"""
            <p:sp><p:nvSpPr><p:cNvPr id="{id}" name="{Escape(name)}"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr><p:spPr>{Transform(box)}<a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/></p:spPr><p:txBody><a:bodyPr wrap="square" lIns="0" rIns="0"><a:normAutofit/></a:bodyPr><a:lstStyle/>{paragraphs}</p:txBody></p:sp>
            """;
    }

    // Each bullet's own bounds, as an even share of the list's box (pointN ids, for beats and the video's layout).
    private static void AddPointBounds(Dictionary<string, DeckBounds> bounds, string id, ListBlock list, Box box, long width, long height)
    {
        if (!id.StartsWith("point", StringComparison.Ordinal) || list.Items.Count == 0)
        {
            return;
        }

        var line = Math.Min(box.H / list.Items.Count, 640080);
        for (var i = 0; i < list.Items.Count; i++)
        {
            bounds[$"point{i + 1}"] = new Box(box.X, box.Y + (i * line), box.W, line).Fraction(width, height);
        }
    }

    private static async Task<string> ChartAsync(SlidePart slide, int id, DeckPlanElement element, ChartSpec spec, Box box, string accent, CancellationToken cancellationToken)
    {
        // The element's kind decides how the chart is drawn; the spec only carries the data.
        spec = spec with
        {
            Kind = element.Chart switch
            {
                DeckChartKind.Pie or DeckChartKind.Donut => ChartKind.Pie,
                DeckChartKind.Line => ChartKind.Line,
                _ when spec.Kind == ChartKind.Scatter => ChartKind.Scatter,
                _ => ChartKind.Bar,
            },
        };
        var part = slide.AddNewPart<ChartPart>();
        await NativeChartWriter.WriteAsync(part, spec, Style(element, spec, accent), cancellationToken).ConfigureAwait(false);
        var relationship = slide.GetIdOfPart(part);
        return $"""
            <p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id="{id}" name="{Escape(element.Id)}"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr><p:xfrm><a:off x="{box.X}" y="{box.Y}"/><a:ext cx="{box.W}" cy="{box.H}"/></p:xfrm><a:graphic><a:graphicData uri="{Cns}"><c:chart xmlns:c="{Cns}" r:id="{relationship}"/></a:graphicData></a:graphic></p:graphicFrame>
            """;
    }

    private static NativeChartStyle Style(DeckPlanElement element, ChartSpec spec, string accent) => new()
    {
        Horizontal = element.Chart == DeckChartKind.Bar,
        Donut = element.Chart == DeckChartKind.Donut,
        Waterfall = element.Chart == DeckChartKind.Waterfall,
        Accent = accent,
        Highlight = [.. element.Highlight.Select(label => spec.Labels.ToList().FindIndex(known => string.Equals(known, label, StringComparison.OrdinalIgnoreCase))).Where(index => index >= 0)],
    };

    private static string Table(int id, DeckPlanElement element, TableBlock table, Box box)
    {
        var columns = Math.Max(1, table.Header.Count);
        var rows = table.Rows.Count + 1;
        var rowHeight = Math.Min(370840L, box.H / Math.Max(1, rows));
        var size = rows > 10 ? 1100 : 1400;
        var columnWidth = box.W / columns;
        var grid = string.Concat(Enumerable.Repeat($"<a:gridCol w=\"{columnWidth}\"/>", columns));
        var xml = new StringBuilder();
        xml.Append($"<a:tr h=\"{rowHeight}\">");
        for (var c = 0; c < columns; c++)
        {
            xml.Append(Cell(c < table.Header.Count ? table.Header[c] : string.Empty, size, bold: true, fill: "accent1", colour: "bg1", right: c > 0));
        }

        xml.Append("</a:tr>");
        foreach (var row in table.Rows)
        {
            var total = row.Count > 0 && string.Equals(row[0], "Total", StringComparison.OrdinalIgnoreCase);
            var highlighted = row.Count > 0 && element.Highlight.Contains(row[0], StringComparer.OrdinalIgnoreCase);
            xml.Append($"<a:tr h=\"{rowHeight}\">");
            for (var c = 0; c < columns; c++)
            {
                xml.Append(Cell(c < row.Count ? row[c] : string.Empty, size, bold: total || highlighted, fill: total ? "bg2" : null, colour: highlighted ? "accent1" : "tx1", right: c > 0));
            }

            xml.Append("</a:tr>");
        }

        return $"""
            <p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id="{id}" name="{Escape(element.Id)}"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp="1"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr><p:xfrm><a:off x="{box.X}" y="{box.Y}"/><a:ext cx="{box.W}" cy="{rowHeight * rows}"/></p:xfrm><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/table"><a:tbl><a:tblPr firstRow="1" bandRow="1"/><a:tblGrid>{grid}</a:tblGrid>{xml}</a:tbl></a:graphicData></a:graphic></p:graphicFrame>
            """;
    }

    private static string Cell(string text, int size, bool bold, string? fill, string colour, bool right) =>
        $"<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:pPr algn=\"{(right ? "r" : "l")}\"/><a:r><a:rPr lang=\"en-US\" sz=\"{size}\"{(bold ? " b=\"1\"" : string.Empty)} dirty=\"0\"><a:solidFill><a:schemeClr val=\"{colour}\"/></a:solidFill></a:rPr><a:t>{Escape(text)}</a:t></a:r></a:p></a:txBody><a:tcPr>{(fill is null ? "<a:noFill/>" : $"<a:solidFill><a:schemeClr val=\"{fill}\"/></a:solidFill>")}</a:tcPr></a:tc>";

    // Each picture is stored once in the deck and shared by every slide that shows it, so a logo on 300 slides costs one copy.
    private static string Picture(SlidePart slide, Dictionary<DeckPicture, ImagePart> images, int id, string name, DeckPicture picture, Box box, bool fit = false)
    {
        if (images.TryGetValue(picture, out var part))
        {
            slide.AddPart(part);
        }
        else
        {
            part = slide.AddImagePart(picture.MediaType == "image/jpeg" ? ImagePartType.Jpeg : ImagePartType.Png);
            using (var stream = new MemoryStream(picture.Content.ToArray(), writable: false))
            {
                part.FeedData(stream);
            }

            images[picture] = part;
        }

        var crop = string.Empty;
        var place = box;
        if (ImageSize.Read(picture.Content.Span) is { } size)
        {
            if (fit)
            {
                // A logo keeps its whole picture, scaled into the box.
                var scale = Math.Min((double)box.W / size.Width, (double)box.H / size.Height);
                var w = (long)(size.Width * scale);
                var h = (long)(size.Height * scale);
                place = new Box(box.Right - w, box.Y + ((box.H - h) / 2), w, h);
            }
            else if (DeckGeometry.Crop(size.Width, size.Height, box) is var (l, t, r, b) && (l | t | r | b) != 0)
            {
                crop = $"<a:srcRect l=\"{l}\" t=\"{t}\" r=\"{r}\" b=\"{b}\"/>";
            }
        }

        return $"""
            <p:pic><p:nvPicPr><p:cNvPr id="{id}" name="{Escape(name)}" descr="{Escape(name)}"/><p:cNvPicPr><a:picLocks noChangeAspect="1"/></p:cNvPicPr><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed="{slide.GetIdOfPart(part)}"/>{crop}<a:stretch><a:fillRect/></a:stretch></p:blipFill><p:spPr>{Transform(place)}<a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr></p:pic>
            """;
    }

    private static void AddNotes(SlidePart slide, NotesMasterPart master, string notes)
    {
        var part = slide.AddNewPart<NotesSlidePart>();
        part.AddPart(master);
        part.AddPart(slide);
        var paragraphs = string.Concat(notes.Split('\n').Select(line => $"<a:p>{Run(line.TrimEnd())}</a:p>"));
        Feed(part, $"""
            <p:notes xmlns:a="{Ans}" xmlns:r="{Rns}" xmlns:p="{Pns}">
              <p:cSld><p:spTree>
                <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
                <p:sp><p:nvSpPr><p:cNvPr id="2" name="Slide Image"/><p:cNvSpPr><a:spLocks noGrp="1" noRot="1" noChangeAspect="1"/></p:cNvSpPr><p:nvPr><p:ph type="sldImg"/></p:nvPr></p:nvSpPr><p:spPr/></p:sp>
                <p:sp><p:nvSpPr><p:cNvPr id="3" name="Notes"/><p:cNvSpPr><a:spLocks noGrp="1"/></p:cNvSpPr><p:nvPr><p:ph type="body" idx="1"/></p:nvPr></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:lstStyle/>{paragraphs}</p:txBody></p:sp>
              </p:spTree></p:cSld>
              <p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>
            </p:notes>
            """);
    }

    private static string Transform(Box box) => $"<a:xfrm><a:off x=\"{box.X}\" y=\"{box.Y}\"/><a:ext cx=\"{box.W}\" cy=\"{box.H}\"/></a:xfrm>";

    private static string Run(string text, int? size = null) =>
        $"<a:r><a:rPr lang=\"en-US\"{(size is { } s ? $" sz=\"{s.ToString(CultureInfo.InvariantCulture)}\"" : string.Empty)} dirty=\"0\"/><a:t>{Escape(text)}</a:t></a:r>";

    private static string Escape(string text) => SecurityElement.Escape(XmlText.Safe(text)) ?? string.Empty;

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        part.FeedData(stream);
    }
}
