using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using NeuRail.Core.Rendering;
using A = DocumentFormat.OpenXml.Drawing;
using C = DocumentFormat.OpenXml.Drawing.Charts;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace NeuRail.Infrastructure.Documents;

/// <summary>
/// Writes a <see cref="DocumentPlan"/> as a Word document with the Open XML SDK (MIT, R3.3): Word's built-in style names
/// (Title, Heading 1–3, List Paragraph, Caption), real bullet and number lists, tables with a header row that repeats,
/// links only where <see cref="DocumentLinks"/> allows, and native charts with their data (<see cref="NativeChartWriter"/>).
/// Text is only ever text: nothing in the plan becomes a field, a macro or an external reference other than a link.
/// </summary>
internal static class OpenXmlDocumentWriter
{
    // A chart is 6 × 3.75 inches, the 640 × 400 board's proportions; 914,400 EMU to the inch.
    private const long ChartWidth = 5_486_400;
    private const long ChartHeight = 3_429_000;
    private const int BulletList = 1;
    private const int NumberedAbstract = 2;

    /// <summary>Writes the document.</summary>
    /// <param name="plan">The document.</param>
    /// <param name="output">Where it goes; left open.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>Notes on what was changed; empty when nothing.</returns>
    public static async Task<IReadOnlyList<string>> WriteAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(output);
        var notes = new List<string>();

        // The package is built in memory: the SDK needs a seekable stream, and the output may not be one.
        using var buffer = new MemoryStream();
        using (var document = WordprocessingDocument.Create(buffer, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            main.Document = new Document(new Body());
            main.AddNewPart<StyleDefinitionsPart>().Styles = Styles();
            var numbering = new Numbering(Abstract(BulletList, NumberFormatValues.Bullet, "•"), Abstract(NumberedAbstract, NumberFormatValues.Decimal, "%1."), new NumberingInstance(new AbstractNumId { Val = BulletList }) { NumberID = BulletList });
            main.AddNewPart<NumberingDefinitionsPart>().Numbering = numbering;
            var writer = new Writer(main, main.Document.Body!, numbering);
            if (plan.Title.Length > 0)
            {
                writer.Body.Append(Paragraph("Title", [Text(plan.Title)]));
            }

            foreach (var block in plan.Blocks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.AddAsync(block, cancellationToken).ConfigureAwait(false);
            }

            writer.Body.Append(new SectionProperties(
                new PageSize { Width = 11_906, Height = 16_838 },
                new PageMargin { Top = 1_134, Bottom = 1_134, Left = 1_134, Right = 1_134, Header = 567, Footer = 567, Gutter = 0 }));
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        return notes;
    }

    private static Run Text(string text, bool bold = false, bool italic = false, string? style = null)
    {
        var properties = new RunProperties();
        if (style is not null)
        {
            properties.Append(new RunStyle { Val = style });
        }

        if (bold)
        {
            properties.Append(new Bold());
        }

        if (italic)
        {
            properties.Append(new Italic());
        }

        var run = properties.HasChildren ? new Run(properties) : new Run();
        var lines = XmlText.Safe(text).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                run.Append(new Break());
            }

            run.Append(new Text(lines[i].Replace("\r", string.Empty, StringComparison.Ordinal)) { Space = SpaceProcessingModeValues.Preserve });
        }

        return run;
    }

    private static Paragraph Paragraph(string? style, IEnumerable<OpenXmlElement> content, JustificationValues? justify = null, int? list = null)
    {
        var properties = new ParagraphProperties();
        if (style is not null)
        {
            properties.Append(new ParagraphStyleId { Val = style });
        }

        if (list is { } id)
        {
            properties.Append(new NumberingProperties(new NumberingLevelReference { Val = 0 }, new NumberingId { Val = id }));
        }

        if (justify is { } value)
        {
            properties.Append(new Justification { Val = value });
        }

        var paragraph = properties.HasChildren ? new Paragraph(properties) : new Paragraph();
        paragraph.Append(content);
        return paragraph;
    }

    private static AbstractNum Abstract(int id, NumberFormatValues format, string text) => new(
        new MultiLevelType { Val = MultiLevelValues.SingleLevel },
        new Level(
            new StartNumberingValue { Val = 1 },
            new NumberingFormat { Val = format },
            new LevelText { Val = text },
            new LevelJustification { Val = LevelJustificationValues.Left },
            new PreviousParagraphProperties(new Indentation { Left = "720", Hanging = "360" }))
        { LevelIndex = 0 })
    { AbstractNumberId = id };

    private static Styles Styles()
    {
        var styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(
                    new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", EastAsia = "Calibri", ComplexScript = "Calibri" },
                    new FontSize { Val = "22" },
                    new FontSizeComplexScript { Val = "22" })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "120", Line = "264", LineRule = LineSpacingRuleValues.Auto }))));
        styles.Append(new Style(new StyleName { Val = "Normal" }, new PrimaryStyle()) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true });
        styles.Append(Heading("Title", "Title", "52", before: "0", outline: null));
        styles.Append(Heading("Heading1", "heading 1", "32", before: "360", outline: 0));
        styles.Append(Heading("Heading2", "heading 2", "28", before: "240", outline: 1));
        styles.Append(Heading("Heading3", "heading 3", "24", before: "200", outline: 2));
        styles.Append(new Style(
            new StyleName { Val = "List Paragraph" },
            new BasedOn { Val = "Normal" },
            new PrimaryStyle(),
            new StyleParagraphProperties(new Indentation { Left = "720" }, new ContextualSpacing()))
        { Type = StyleValues.Paragraph, StyleId = "ListParagraph" });
        styles.Append(new Style(
            new StyleName { Val = "caption" },
            new BasedOn { Val = "Normal" },
            new NextParagraphStyle { Val = "Normal" },
            new PrimaryStyle(),
            new StyleParagraphProperties(new KeepNext(), new SpacingBetweenLines { Before = "120", After = "60" }),
            new StyleRunProperties(new Bold(), new FontSize { Val = "20" }))
        { Type = StyleValues.Paragraph, StyleId = "Caption" });
        styles.Append(new Style(
            new StyleName { Val = "Code Block" },
            new BasedOn { Val = "Normal" },
            new StyleParagraphProperties(new Shading { Val = ShadingPatternValues.Clear, Fill = "F2F2F2" }, new SpacingBetweenLines { After = "120", Line = "240", LineRule = LineSpacingRuleValues.Auto }),
            new StyleRunProperties(new RunFonts { Ascii = "Courier New", HighAnsi = "Courier New", ComplexScript = "Courier New" }, new FontSize { Val = "19" }))
        { Type = StyleValues.Paragraph, StyleId = "CodeBlock" });
        styles.Append(new Style(
            new StyleName { Val = "Code" },
            new StyleRunProperties(new RunFonts { Ascii = "Courier New", HighAnsi = "Courier New", ComplexScript = "Courier New" }))
        { Type = StyleValues.Character, StyleId = "Code" });
        styles.Append(new Style(
            new StyleName { Val = "Hyperlink" },
            new StyleRunProperties(new Color { Val = "0563C1" }, new Underline { Val = UnderlineValues.Single }))
        { Type = StyleValues.Character, StyleId = "Hyperlink" });
        styles.Append(new Style(
            new StyleName { Val = "Table Grid" },
            new StyleParagraphProperties(new SpacingBetweenLines { After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto }),
            new StyleTableProperties(
                new TableBorders(
                    new TopBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new RightBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" }),
                new TableCellMarginDefault(new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellLeftMargin { Width = 100, Type = TableWidthValues.Dxa }, new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa }, new TableCellRightMargin { Width = 100, Type = TableWidthValues.Dxa })))
        { Type = StyleValues.Table, StyleId = "TableGrid" });
        return styles;
    }

    private static Style Heading(string id, string name, string size, string before, int? outline)
    {
        var paragraph = new StyleParagraphProperties(new KeepNext(), new SpacingBetweenLines { Before = before, After = "120" });
        if (outline is { } level)
        {
            paragraph.Append(new OutlineLevel { Val = level });
        }

        return new Style(
            new StyleName { Val = name },
            new BasedOn { Val = "Normal" },
            new NextParagraphStyle { Val = "Normal" },
            new PrimaryStyle(),
            paragraph,
            new StyleRunProperties(new Bold(), new Color { Val = "1F3864" }, new FontSize { Val = size }, new FontSizeComplexScript { Val = size }))
        { Type = StyleValues.Paragraph, StyleId = id };
    }

    private sealed class Writer(MainDocumentPart main, Body body, Numbering numbering)
    {
        private int _lists = BulletList;
        private uint _drawings;

        public Body Body => body;

        public async Task AddAsync(DocumentBlock block, CancellationToken cancellationToken)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    body.Append(Paragraph($"Heading{Math.Clamp(heading.Level, 1, 3)}", Runs(heading.Runs)));
                    break;
                case ParagraphBlock paragraph when paragraph.IsCode:
                    body.Append(Paragraph("CodeBlock", [Text(TextRun.Plain(paragraph.Runs))]));
                    break;
                case ParagraphBlock paragraph:
                    body.Append(Paragraph(null, Runs(paragraph.Runs)));
                    break;
                case ListBlock list:
                    var id = list.Ordered ? NewNumbering() : BulletList;
                    foreach (var item in list.Items)
                    {
                        body.Append(Paragraph("ListParagraph", Runs(item), list: id));
                    }

                    break;
                case TableBlock table:
                    AddTable(table);
                    break;
                case ChartBlock chart:
                    await AddChartAsync(chart, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        // Each numbered list starts again at 1: a new instance of the numbered list with its start overridden.
        private int NewNumbering()
        {
            var id = ++_lists;
            numbering.Append(new NumberingInstance(
                new AbstractNumId { Val = NumberedAbstract },
                new LevelOverride(new StartOverrideNumberingValue { Val = 1 }) { LevelIndex = 0 })
            { NumberID = id });
            return id;
        }

        private List<OpenXmlElement> Runs(IReadOnlyList<TextRun> runs)
        {
            var content = new List<OpenXmlElement>();
            foreach (var run in runs)
            {
                if (run.Link is { } link && DocumentLinks.IsAllowed(link) && Uri.TryCreate(link, UriKind.Absolute, out var address))
                {
                    var relationship = main.AddHyperlinkRelationship(address, true);
                    content.Add(new Hyperlink(Text(run.Text, run.Bold, run.Italic, "Hyperlink")) { Id = relationship.Id, History = true });
                }
                else
                {
                    content.Add(Text(run.Text, run.Bold, run.Italic, run.Code ? "Code" : null));
                }
            }

            return content;
        }

        private void AddTable(TableBlock block)
        {
            if (block.Caption.Length > 0)
            {
                body.Append(Paragraph("Caption", [Text(block.Caption)]));
            }

            var table = new Table(new TableProperties(
                new TableStyle { Val = "TableGrid" },
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableLook { Val = "04A0" }));
            var columns = Math.Max(block.Header.Count, 1);
            table.Append(new TableGrid([.. Enumerable.Range(0, columns).Select(_ => new GridColumn { Width = (9_638 / columns).ToString(System.Globalization.CultureInfo.InvariantCulture) })]));
            table.Append(Row(block, block.Header, header: true));
            foreach (var row in block.Rows)
            {
                table.Append(Row(block, row, header: false));
            }

            body.Append(table);

            // Word needs a paragraph between two tables, and after a table at the end of a cell or body.
            body.Append(new Paragraph());
        }

        private static TableRow Row(TableBlock block, IReadOnlyList<string> cells, bool header)
        {
            var row = header ? new TableRow(new TableRowProperties(new TableHeader(), new CantSplit())) : new TableRow(new TableRowProperties(new CantSplit()));
            var count = Math.Max(block.Header.Count, 1);
            for (var i = 0; i < count; i++)
            {
                var text = i < cells.Count ? cells[i] : string.Empty;
                var justify = block.IsNumber(i) ? JustificationValues.Right : (JustificationValues?)null;
                var properties = header ? new TableCellProperties(new Shading { Val = ShadingPatternValues.Clear, Fill = "F2F2F2" }) : new TableCellProperties();
                row.Append(new TableCell(properties, Paragraph(null, [Text(text, bold: header)], justify)));
            }

            return row;
        }

        private async Task AddChartAsync(ChartBlock block, CancellationToken cancellationToken)
        {
            var part = main.AddNewPart<ChartPart>();
            await NativeChartWriter.WriteAsync(part, block.Spec, cancellationToken).ConfigureAwait(false);
            var id = ++_drawings;
            var title = block.Spec.Title.Length > 0 ? block.Spec.Title : "Chart";
            var inline = new DW.Inline(
                new DW.Extent { Cx = ChartWidth, Cy = ChartHeight },
                new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
                new DW.DocProperties { Id = id, Name = $"Chart {id}", Description = XmlText.Safe(title) },
                new DW.NonVisualGraphicFrameDrawingProperties(),
                new A.Graphic(new A.GraphicData(new C.ChartReference { Id = main.GetIdOfPart(part) })
                {
                    Uri = "http://schemas.openxmlformats.org/drawingml/2006/chart",
                }))
            {
                DistanceFromTop = 0,
                DistanceFromBottom = 0,
                DistanceFromLeft = 0,
                DistanceFromRight = 0,
            };
            body.Append(Paragraph(null, [new Run(new Drawing(inline))]));
        }
    }
}
