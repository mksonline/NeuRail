using System.Globalization;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Infrastructure.Spreadsheets;
using Table = NeuRail.Core.Data.Table;

namespace NeuRail.Infrastructure.Documents;

/// <summary>
/// Writes a <see cref="ChartSpec"/> as a native Office chart (R3.19, DEC-094): a DrawingML chart part with the values cached
/// in it and the data in an embedded workbook, so Word (now) and PowerPoint (M13.1) show a chart the reader can edit. The
/// part is the same <see cref="ChartPart"/> class in both packages, so one writer serves them. Colours come from
/// <see cref="ChartGeometry.Palette"/>, so the native chart matches the SVG and PDF drawings.
/// </summary>
internal static class NativeChartWriter
{
    private const string ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string RelationshipNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Sheet = "Sheet1";
    private const string Muted = "#C9CED6";
    private const string Positive = "#2DA44E";
    private const string Negative = "#CF222E";

    /// <summary>Fills a chart part: the chart XML and its embedded workbook.</summary>
    /// <param name="part">The empty chart part.</param>
    /// <param name="spec">The chart.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the part is filled.</returns>
    public static Task WriteAsync(ChartPart part, ChartSpec spec, CancellationToken cancellationToken) =>
        WriteAsync(part, spec, NativeChartStyle.Default, cancellationToken);

    /// <summary>Fills a chart part in a style: horizontal bars, a donut, a waterfall, an accent colour and highlighted points.</summary>
    /// <param name="part">The empty chart part.</param>
    /// <param name="spec">The chart.</param>
    /// <param name="style">How to draw it.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the part is filled.</returns>
    public static async Task WriteAsync(ChartPart part, ChartSpec spec, NativeChartStyle style, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(style);
        if (style.Waterfall && spec.Series.Count == 1)
        {
            style = style with { Negative = [.. spec.Series[0].Values.Select(value => (value ?? 0m) < 0m)] };
            spec = Waterfall(spec);
        }
        var embedded = part.AddEmbeddedPackagePart(EmbeddedPackagePartType.Xlsx);
        using (var workbook = new MemoryStream())
        {
            await new OpenXmlSpreadsheetWriter().WriteXlsxAsync([Data(spec)], workbook, cancellationToken).ConfigureAwait(false);
            workbook.Position = 0;
            embedded.FeedData(workbook);
        }

        using var xml = new MemoryStream();
        using (var writer = XmlWriter.Create(xml, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false }))
        {
            Write(writer, spec, style, part.GetIdOfPart(embedded));
        }

        xml.Position = 0;
        part.FeedData(xml);
    }

    /// <summary>The chart's data as the embedded workbook's one sheet: the labels (or x values), then a column per series.</summary>
    /// <param name="spec">The chart.</param>
    /// <returns>The table.</returns>
    internal static Table Data(ChartSpec spec)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scatter = spec.Kind == ChartKind.Scatter && spec.X is not null;
        var columns = new List<TableColumn> { new(Unique(spec.XLabel.Length > 0 ? spec.XLabel : "Label", names), scatter ? ColumnType.Number : ColumnType.Text) };
        columns.AddRange(spec.Series.Select((series, i) => new TableColumn(Unique(series.Name.Length > 0 ? series.Name : $"Series {i + 1}", names), ColumnType.Number)));
        var rows = spec.Labels.Select((label, i) => (IReadOnlyList<object?>)[
            scatter ? spec.X![i] : label,
            .. spec.Series.Select(series => (object?)(i < series.Values.Count ? series.Values[i] : null))]).ToList();
        return new Table(Sheet, columns, rows);
    }

    private static string Unique(string name, HashSet<string> taken)
    {
        var clean = name.Length > TableLimits.MaxNameLength ? name[..TableLimits.MaxNameLength] : name;
        var candidate = clean;
        for (var number = 2; !taken.Add(candidate); number++)
        {
            var suffix = $" ({number})";
            candidate = (clean.Length + suffix.Length > TableLimits.MaxNameLength ? clean[..(TableLimits.MaxNameLength - suffix.Length)] : clean) + suffix;
        }

        return candidate;
    }

    // A waterfall as a stacked column: an invisible base, then each change from where the last one ended.
    internal static ChartSpec Waterfall(ChartSpec spec)
    {
        var values = spec.Series[0].Values;
        var bases = new decimal?[values.Count];
        var changes = new decimal?[values.Count];
        var level = 0m;
        for (var i = 0; i < values.Count; i++)
        {
            var value = values[i] ?? 0m;
            bases[i] = Math.Min(level, level + value);
            changes[i] = Math.Abs(value);
            level += value;
        }

        return spec with
        {
            Kind = ChartKind.Stacked,
            Series = [new ChartSeries("Base", bases), new ChartSeries(spec.Series[0].Name.Length > 0 ? spec.Series[0].Name : "Change", changes)],
        };
    }

    private static void Write(XmlWriter xml, ChartSpec spec, NativeChartStyle style, string workbookId)
    {
        xml.WriteStartElement("c", "chartSpace", ChartNs);
        xml.WriteAttributeString("xmlns", "a", null, DrawingNs);
        xml.WriteAttributeString("xmlns", "r", null, RelationshipNs);
        Value(xml, "roundedCorners", "0");
        xml.WriteStartElement("chart", ChartNs);
        if (spec.Title.Length > 0)
        {
            Title(xml, spec.Title);
            Value(xml, "autoTitleDeleted", "0");
        }
        else
        {
            Value(xml, "autoTitleDeleted", "1");
        }

        xml.WriteStartElement("plotArea", ChartNs);
        xml.WriteElementString("layout", ChartNs, string.Empty);
        switch (spec.Kind)
        {
            case ChartKind.Pie:
                Pie(xml, spec, style);
                break;
            case ChartKind.Scatter when spec.X is not null:
                Scatter(xml, spec);
                break;
            case ChartKind.Line:
                Lines(xml, spec);
                break;
            default:
                Bars(xml, spec, style);
                break;
        }

        xml.WriteEndElement();
        if (spec.Kind == ChartKind.Pie || (spec.Series.Count > 1 && !style.Waterfall))
        {
            xml.WriteStartElement("legend", ChartNs);
            Value(xml, "legendPos", "b");
            Value(xml, "overlay", "0");
            xml.WriteEndElement();
        }

        Value(xml, "plotVisOnly", "1");
        Value(xml, "dispBlanksAs", "gap");
        xml.WriteEndElement();
        xml.WriteStartElement("externalData", ChartNs);
        xml.WriteAttributeString("r", "id", RelationshipNs, workbookId);
        Value(xml, "autoUpdate", "0");
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Bars(XmlWriter xml, ChartSpec spec, NativeChartStyle style)
    {
        var stacked = spec.Kind == ChartKind.Stacked;
        xml.WriteStartElement("barChart", ChartNs);
        Value(xml, "barDir", style.Horizontal ? "bar" : "col");
        Value(xml, "grouping", stacked ? "stacked" : "clustered");
        Value(xml, "varyColors", "0");
        for (var i = 0; i < spec.Series.Count; i++)
        {
            SeriesStart(xml, spec, i);
            if (style.Waterfall && i == 0)
            {
                // The waterfall's base is there only to lift the changes.
                xml.WriteStartElement("spPr", ChartNs);
                xml.WriteElementString("a", "noFill", DrawingNs, string.Empty);
                xml.WriteEndElement();
            }
            else
            {
                Fill(xml, SeriesColour(spec, style, i));
            }

            Value(xml, "invertIfNegative", "0");
            Points(xml, spec, style, i);
            Categories(xml, spec);
            Values(xml, "val", spec, i);
            xml.WriteEndElement();
        }

        Value(xml, "gapWidth", "80");
        if (stacked)
        {
            Value(xml, "overlap", "100");
        }

        Axes(xml);
        xml.WriteEndElement();
        CategoryAxis(xml, 1, 2, spec.XLabel, style.Horizontal);
        ValueAxis(xml, 2, 1, style.Horizontal ? "b" : "l", spec.YLabel, grid: true);
    }

    // A single series takes the accent; highlighted points keep it while the rest turn grey (spec "Building charts").
    private static string SeriesColour(ChartSpec spec, NativeChartStyle style, int series)
    {
        if (style.Waterfall)
        {
            return Positive;
        }

        var single = spec.Series.Count == 1;
        return single && style.Highlight.Count > 0 ? Muted : single && style.Accent is { } accent ? accent : ChartGeometry.Palette[series % ChartGeometry.Palette.Count];
    }

    private static void Points(XmlWriter xml, ChartSpec spec, NativeChartStyle style, int series)
    {
        var colours = new SortedDictionary<int, string>();
        if (style.Waterfall && series == 1)
        {
            for (var i = 0; i < style.Negative.Count; i++)
            {
                if (style.Negative[i])
                {
                    colours[i] = Negative;
                }
            }
        }
        else if (!style.Waterfall && spec.Series.Count == 1)
        {
            foreach (var index in style.Highlight.Where(index => index >= 0 && index < spec.Labels.Count))
            {
                colours[index] = style.Accent ?? ChartGeometry.Palette[0];
            }
        }

        foreach (var (index, colour) in colours)
        {
            xml.WriteStartElement("dPt", ChartNs);
            Value(xml, "idx", index.ToString(CultureInfo.InvariantCulture));
            Value(xml, "invertIfNegative", "0");
            Value(xml, "bubble3D", "0");
            Fill(xml, colour);
            xml.WriteEndElement();
        }
    }

    private static void Lines(XmlWriter xml, ChartSpec spec)
    {
        xml.WriteStartElement("lineChart", ChartNs);
        Value(xml, "grouping", "standard");
        Value(xml, "varyColors", "0");
        for (var i = 0; i < spec.Series.Count; i++)
        {
            var colour = ChartGeometry.Palette[i % ChartGeometry.Palette.Count];
            SeriesStart(xml, spec, i);
            Line(xml, colour);
            Marker(xml, colour);
            Categories(xml, spec);
            Values(xml, "val", spec, i);
            Value(xml, "smooth", "0");
            xml.WriteEndElement();
        }

        Value(xml, "marker", "1");
        Axes(xml);
        xml.WriteEndElement();
        CategoryAxis(xml, 1, 2, spec.XLabel);
        ValueAxis(xml, 2, 1, "l", spec.YLabel, grid: true);
    }

    private static void Scatter(XmlWriter xml, ChartSpec spec)
    {
        xml.WriteStartElement("scatterChart", ChartNs);
        Value(xml, "scatterStyle", "lineMarker");
        Value(xml, "varyColors", "0");
        for (var i = 0; i < spec.Series.Count; i++)
        {
            var colour = ChartGeometry.Palette[i % ChartGeometry.Palette.Count];
            SeriesStart(xml, spec, i);
            xml.WriteStartElement("spPr", ChartNs);
            xml.WriteStartElement("a", "ln", DrawingNs);
            xml.WriteAttributeString("w", "19050");
            xml.WriteElementString("a", "noFill", DrawingNs, string.Empty);
            xml.WriteEndElement();
            xml.WriteEndElement();
            Marker(xml, colour);
            Numbers(xml, "xVal", Range(0, spec.Labels.Count), spec.X!);
            Values(xml, "yVal", spec, i);
            Value(xml, "smooth", "0");
            xml.WriteEndElement();
        }

        Axes(xml);
        xml.WriteEndElement();
        ValueAxis(xml, 1, 2, "b", spec.XLabel, grid: false);
        ValueAxis(xml, 2, 1, "l", spec.YLabel, grid: true);
    }

    private static void Pie(XmlWriter xml, ChartSpec spec, NativeChartStyle style)
    {
        xml.WriteStartElement(style.Donut ? "doughnutChart" : "pieChart", ChartNs);
        Value(xml, "varyColors", "1");
        if (spec.Series.Count > 0)
        {
            SeriesStart(xml, spec, 0);
            for (var slice = 0; slice < spec.Labels.Count; slice++)
            {
                xml.WriteStartElement("dPt", ChartNs);
                Value(xml, "idx", slice.ToString(CultureInfo.InvariantCulture));
                Value(xml, "bubble3D", "0");
                xml.WriteStartElement("spPr", ChartNs);
                SolidFill(xml, ChartGeometry.Palette[slice % ChartGeometry.Palette.Count]);
                xml.WriteStartElement("a", "ln", DrawingNs);
                xml.WriteAttributeString("w", "19050");
                SolidFill(xml, "#ffffff");
                xml.WriteEndElement();
                xml.WriteEndElement();
                xml.WriteEndElement();
            }

            Categories(xml, spec);
            Values(xml, "val", spec, 0);
            xml.WriteEndElement();
        }

        Value(xml, "firstSliceAng", "0");
        if (style.Donut)
        {
            Value(xml, "holeSize", "55");
        }

        xml.WriteEndElement();
    }

    private static void SeriesStart(XmlWriter xml, ChartSpec spec, int index)
    {
        var number = index.ToString(CultureInfo.InvariantCulture);
        xml.WriteStartElement("ser", ChartNs);
        Value(xml, "idx", number);
        Value(xml, "order", number);
        xml.WriteStartElement("tx", ChartNs);
        xml.WriteStartElement("strRef", ChartNs);
        xml.WriteElementString("f", ChartNs, $"{Sheet}!${Column(index + 1)}$1");
        xml.WriteStartElement("strCache", ChartNs);
        Value(xml, "ptCount", "1");
        Point(xml, 0, spec.Series[index].Name.Length > 0 ? spec.Series[index].Name : $"Series {index + 1}");
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Categories(XmlWriter xml, ChartSpec spec)
    {
        xml.WriteStartElement("cat", ChartNs);
        xml.WriteStartElement("strRef", ChartNs);
        xml.WriteElementString("f", ChartNs, Range(0, spec.Labels.Count));
        xml.WriteStartElement("strCache", ChartNs);
        Value(xml, "ptCount", spec.Labels.Count.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < spec.Labels.Count; i++)
        {
            Point(xml, i, spec.Labels[i]);
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Values(XmlWriter xml, string element, ChartSpec spec, int series) =>
        Numbers(xml, element, Range(series + 1, spec.Labels.Count), spec.Series[series].Values);

    private static void Numbers(XmlWriter xml, string element, string formula, IReadOnlyList<decimal?> values)
    {
        xml.WriteStartElement(element, ChartNs);
        xml.WriteStartElement("numRef", ChartNs);
        xml.WriteElementString("f", ChartNs, formula);
        xml.WriteStartElement("numCache", ChartNs);
        xml.WriteElementString("formatCode", ChartNs, "General");
        Value(xml, "ptCount", values.Count.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is { } value)
            {
                Point(xml, i, value.ToString(CultureInfo.InvariantCulture));
            }
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Point(XmlWriter xml, int index, string text)
    {
        xml.WriteStartElement("pt", ChartNs);
        xml.WriteAttributeString("idx", index.ToString(CultureInfo.InvariantCulture));
        xml.WriteElementString("v", ChartNs, XmlText.Safe(text));
        xml.WriteEndElement();
    }

    private static void Axes(XmlWriter xml)
    {
        Value(xml, "axId", "1");
        Value(xml, "axId", "2");
    }

    private static void CategoryAxis(XmlWriter xml, int id, int cross, string title, bool horizontal = false)
    {
        xml.WriteStartElement("catAx", ChartNs);
        AxisStart(xml, id, horizontal ? "l" : "b", title, grid: false, reverse: horizontal);
        Value(xml, "crossAx", cross.ToString(CultureInfo.InvariantCulture));
        Value(xml, "crosses", "autoZero");
        Value(xml, "auto", "1");
        Value(xml, "lblAlgn", "ctr");
        Value(xml, "lblOffset", "100");
        Value(xml, "noMultiLvlLbl", "0");
        xml.WriteEndElement();
    }

    private static void ValueAxis(XmlWriter xml, int id, int cross, string position, string title, bool grid)
    {
        xml.WriteStartElement("valAx", ChartNs);
        AxisStart(xml, id, position, title, grid);
        Value(xml, "crossAx", cross.ToString(CultureInfo.InvariantCulture));
        Value(xml, "crosses", "autoZero");
        Value(xml, "crossBetween", "between");
        xml.WriteEndElement();
    }

    private static void AxisStart(XmlWriter xml, int id, string position, string title, bool grid, bool reverse = false)
    {
        Value(xml, "axId", id.ToString(CultureInfo.InvariantCulture));
        xml.WriteStartElement("scaling", ChartNs);
        // Horizontal bars list the first category at the top.
        Value(xml, "orientation", reverse ? "maxMin" : "minMax");
        xml.WriteEndElement();
        Value(xml, "delete", "0");
        Value(xml, "axPos", position);
        if (grid)
        {
            xml.WriteStartElement("majorGridlines", ChartNs);
            xml.WriteStartElement("spPr", ChartNs);
            xml.WriteStartElement("a", "ln", DrawingNs);
            SolidFill(xml, ChartGeometry.Grid);
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        if (title.Length > 0)
        {
            Title(xml, title);
        }

        xml.WriteStartElement("numFmt", ChartNs);
        xml.WriteAttributeString("formatCode", "General");
        xml.WriteAttributeString("sourceLinked", "1");
        xml.WriteEndElement();
        Value(xml, "majorTickMark", "out");
        Value(xml, "minorTickMark", "none");
        Value(xml, "tickLblPos", "nextTo");
    }

    private static void Title(XmlWriter xml, string text)
    {
        xml.WriteStartElement("title", ChartNs);
        xml.WriteStartElement("tx", ChartNs);
        xml.WriteStartElement("rich", ChartNs);
        xml.WriteElementString("a", "bodyPr", DrawingNs, string.Empty);
        xml.WriteStartElement("a", "p", DrawingNs);
        xml.WriteStartElement("a", "r", DrawingNs);
        xml.WriteElementString("a", "t", DrawingNs, XmlText.Safe(text));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
        Value(xml, "overlay", "0");
        xml.WriteEndElement();
    }

    private static void Fill(XmlWriter xml, string colour)
    {
        xml.WriteStartElement("spPr", ChartNs);
        SolidFill(xml, colour);
        xml.WriteEndElement();
    }

    private static void Line(XmlWriter xml, string colour)
    {
        xml.WriteStartElement("spPr", ChartNs);
        xml.WriteStartElement("a", "ln", DrawingNs);
        xml.WriteAttributeString("w", "28575");
        xml.WriteAttributeString("cap", "rnd");
        SolidFill(xml, colour);
        xml.WriteElementString("a", "round", DrawingNs, string.Empty);
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Marker(XmlWriter xml, string colour)
    {
        xml.WriteStartElement("marker", ChartNs);
        Value(xml, "symbol", "circle");
        Value(xml, "size", "6");
        Fill(xml, colour);
        xml.WriteEndElement();
    }

    private static void SolidFill(XmlWriter xml, string colour)
    {
        xml.WriteStartElement("a", "solidFill", DrawingNs);
        xml.WriteStartElement("a", "srgbClr", DrawingNs);
        xml.WriteAttributeString("val", colour.TrimStart('#').ToUpperInvariant());
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Value(XmlWriter xml, string element, string value)
    {
        xml.WriteStartElement(element, ChartNs);
        xml.WriteAttributeString("val", value);
        xml.WriteEndElement();
    }

    // The data rows of a sheet column: row 1 holds the names, so values start in row 2.
    private static string Range(int column, int count) =>
        $"{Sheet}!${Column(column)}$2:${Column(column)}${Math.Max(count, 1) + 1}";

    private static string Column(int index) => ((char)('A' + index)).ToString();
}

/// <summary>How <see cref="NativeChartWriter"/> draws a chart beyond its <see cref="ChartSpec"/> (M13.1, DEC-095).</summary>
internal sealed record NativeChartStyle
{
    /// <summary>The plain style: the palette's colours, vertical bars.</summary>
    public static NativeChartStyle Default { get; } = new();

    /// <summary>Bars run left to right, the first category at the top.</summary>
    public bool Horizontal { get; init; }

    /// <summary>A pie with a hole.</summary>
    public bool Donut { get; init; }

    /// <summary>One series drawn as a waterfall: each value a step up (green) or down (red) from the last.</summary>
    public bool Waterfall { get; init; }

    /// <summary>The colour of a single series, such as the template's accent; null for the palette's first.</summary>
    public string? Accent { get; init; }

    /// <summary>The points (label indexes) to keep in the accent while the rest turn grey; one series only.</summary>
    public IReadOnlyList<int> Highlight { get; init; } = [];

    /// <summary>Which of a waterfall's steps go down; set by the writer.</summary>
    public IReadOnlyList<bool> Negative { get; init; } = [];
}
