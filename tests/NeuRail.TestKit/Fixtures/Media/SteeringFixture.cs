using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace NeuRail.TestKit.Media;

/// <summary>
/// The steering-committee example of the media guide (iteration 3 §9), built in code and shared by M13.1–M13.3: two
/// workbooks with merged multi-row headers, formulas with and without cached values, an Excel Table, a defined name and
/// Total rows; small PNG pictures; and the ten-slide storyboard.
/// </summary>
public static class SteeringFixture
{
    /// <summary>The quarters in the Orders sheet.</summary>
    public static IReadOnlyList<string> Quarters { get; } = ["Q1", "Q2", "Q3", "Q4"];

    /// <summary>The regions in the Orders sheet, largest first.</summary>
    public static IReadOnlyList<string> Regions { get; } = ["Ontario", "Quebec", "British Columbia", "Alberta", "Atlantic", "Prairies", "North"];

    /// <summary>The workstreams in the Budget sheet.</summary>
    public static IReadOnlyList<string> Workstreams { get; } = ["Platform", "Integration", "Data", "Change"];

    /// <summary>The presentation storyboard as text.</summary>
    public static string Storyboard => Fixtures.ReadFile("Media.steering-storyboard.txt");

    /// <summary>Every file of the example by name: the two workbooks, the pictures and <c>storyboard.txt</c>.</summary>
    public static IReadOnlyDictionary<string, byte[]> Files() => new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Sales_Ops_2026.xlsx"] = SalesWorkbook(),
        ["Program_Budget_2026.xlsx"] = BudgetWorkbook(),
        ["company_logo.png"] = Png(64, 32, 0x1F, 0x6F, 0xEB),
        ["fulfilment_centre.png"] = Png(160, 90, 0x60, 0x70, 0x80),
        ["context_view.png"] = Png(160, 90, 0xE0, 0xE0, 0xE0),
        ["integration_view.png"] = Png(160, 90, 0xD0, 0xE0, 0xF0),
        ["deployment_view.png"] = Png(160, 90, 0xF0, 0xE0, 0xD0),
        ["storyboard.txt"] = System.Text.Encoding.UTF8.GetBytes(Storyboard),
    };

    /// <summary>Revenue › Actual of one order row, so tests can compute the expected figures.</summary>
    public static decimal Actual(int quarter, int region, int channel) => (1000m - (region * 120m)) * (1 + (quarter * 0.1m)) * (channel == 0 ? 1.3m : 0.7m);

    /// <summary>Revenue › Target of one order row.</summary>
    public static decimal Target(int quarter, int region, int channel) => Math.Round(Actual(quarter, region, channel) / (quarter == 2 ? 1.12m : 1.02m), 2);

    /// <summary>Orders of one order row.</summary>
    public static decimal Orders(int quarter, int region, int channel) => 50m + (region * 3m) + (quarter * 5m) + (channel == 0 ? (region == 6 ? -40m : 20m) : 0m);

    /// <summary>
    /// Sales_Ops_2026.xlsx: sheet Orders with Quarter, Region Name, Channel and Orders merged over two header rows,
    /// Revenue merged over Actual and Target, Margin % a formula with its cached value, a Grand total row; sheet Regions
    /// with an Excel Table "RegionList".
    /// </summary>
    public static byte[] SalesWorkbook()
    {
        var orders = new List<object?[]>
        {
            new object?[] { "Quarter", "Region Name", "Channel", "Orders", "Revenue", null, "Margin %" },
            new object?[] { null, null, null, null, "Actual", "Target", null },
        };
        for (var q = 0; q < Quarters.Count; q++)
        {
            for (var r = 0; r < Regions.Count; r++)
            {
                for (var c = 0; c < 2; c++)
                {
                    orders.Add([Quarters[q], Regions[r], c == 0 ? "Online" : "Store", Orders(q, r, c), Math.Round(Actual(q, r, c), 2), Target(q, r, c), new Formula("E{row}*0+0.25", 0.25m)]);
                }
            }
        }

        orders.Add(["Grand total", null, null, null, new Formula("SUM(E3:E58)", 0m), null, null]);
        var regions = new List<object?[]> { new object?[] { "Region", "Manager", "Headcount" } };
        regions.AddRange(Regions.Select((region, i) => new object?[] { region, $"Manager {i + 1}", 10m + i }));
        return Workbook(
            [("Orders", orders, ["A1:A2", "B1:B2", "C1:C2", "D1:D2", "E1:F1", "G1:G2"], [4, 5]), ("Regions", regions, [], [])],
            table: ("Regions", "RegionList", $"A1:C{regions.Count}"),
            name: null);
    }

    /// <summary>
    /// Program_Budget_2026.xlsx: sheet Budget with Workstream, Quarter, Planned, Actual and Variance (formulas with cached
    /// values), Forecast (one formula linking another workbook with no cached value, in F12), a Total row; the defined name
    /// "BudgetTable"; sheet Milestones.
    /// </summary>
    public static byte[] BudgetWorkbook()
    {
        var rows = new List<object?[]> { new object?[] { "Workstream", "Quarter", "Planned", "Actual", "Variance", "Forecast" } };
        foreach (var (workstream, w) in Workstreams.Select((name, i) => (name, i)))
        {
            for (var q = 0; q < Quarters.Count; q++)
            {
                var planned = 100_000m + (w * 25_000m) + (q * 5_000m);
                var actual = workstream == "Integration" ? planned * 1.08m : planned * 0.94m;
                var row = rows.Count + 1;
                rows.Add([workstream, Quarters[q], planned, new Formula($"C{row}*1", actual), new Formula($"D{row}-C{row}", actual - planned), row == 12 ? new Formula("[Other.xlsx]Sheet1!A1", null) : new Formula($"D{row}", actual)]);
            }
        }

        rows.Add(["Total", null, new Formula("SUM(C2:C17)", 0m), null, null, null]);
        var milestones = new List<object?[]>
        {
            new object?[] { "Milestone", "Date" },
            new object?[] { "Fulfilment centre opens", new DateTime(2027, 3, 1) },
            new object?[] { "Phase 2 integration", new DateTime(2027, 4, 1) },
        };
        return Workbook([("Budget", rows, [], [2, 3, 4, 5]), ("Milestones", milestones, [], [])], table: null, name: ("BudgetTable", "Budget!$A$1:$E$17"));
    }

    /// <summary>A solid-colour PNG.</summary>
    public static byte[] Png(int width, int height, byte red, byte green, byte blue)
    {
        var raw = new byte[height * ((width * 3) + 1)];
        for (var y = 0; y < height; y++)
        {
            var at = y * ((width * 3) + 1);
            for (var x = 0; x < width; x++)
            {
                raw[at + 1 + (x * 3)] = red;
                raw[at + 2 + (x * 3)] = green;
                raw[at + 3 + (x * 3)] = blue;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BigEndian(header, 0, width);
        BigEndian(header, 4, height);
        header[8] = 8;
        header[9] = 2;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    // The workbook as raw SpreadsheetML in a zip (BCL only, so the test kit needs no Office package).
    private static byte[] Workbook(IReadOnlyList<(string Name, List<object?[]> Rows, string[] Merged, int[] Currency)> sheets, (string Sheet, string Name, string Reference)? table, (string Name, string Reference)? name)
    {
        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var types = new StringBuilder("""<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
            var workbookRelationships = new StringBuilder($"""<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="{PackageRelationships}"><Relationship Id="rIdStyles" Type="{Relationships}/styles" Target="styles.xml"/>""");
            var sheetList = new StringBuilder();
            for (var s = 0; s < sheets.Count; s++)
            {
                var (sheetName, rows, merged, currency) = sheets[s];
                var number = s + 1;
                var xml = new StringBuilder($"""<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="{Main}" xmlns:r="{Relationships}"><sheetData>""");
                for (var r = 0; r < rows.Count; r++)
                {
                    xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{r + 1}\">");
                    for (var c = 0; c < rows[r].Length; c++)
                    {
                        xml.Append(Cell(rows[r][c], c, r, currency.Contains(c)));
                    }

                    xml.Append("</row>");
                }

                xml.Append("</sheetData>");
                if (merged.Length > 0)
                {
                    xml.Append(CultureInfo.InvariantCulture, $"<mergeCells count=\"{merged.Length}\">").AppendJoin(string.Empty, merged.Select(reference => $"<mergeCell ref=\"{reference}\"/>")).Append("</mergeCells>");
                }

                if (table is { } definition && definition.Sheet == sheetName)
                {
                    var headers = rows[0].Select(value => value?.ToString() ?? string.Empty).ToList();
                    var columns = string.Concat(headers.Select((header, i) => $"<tableColumn id=\"{i + 1}\" name=\"{SecurityElement.Escape(header)}\"/>"));
                    Entry(zip, "xl/tables/table1.xml", $"""<?xml version="1.0" encoding="UTF-8"?><table xmlns="{Main}" id="1" name="{definition.Name}" displayName="{definition.Name}" ref="{definition.Reference}"><autoFilter ref="{definition.Reference}"/><tableColumns count="{headers.Count}">{columns}</tableColumns><tableStyleInfo name="TableStyleMedium2" showRowStripes="1"/></table>""");
                    Entry(zip, $"xl/worksheets/_rels/sheet{number}.xml.rels", $"""<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="{PackageRelationships}"><Relationship Id="rIdTable" Type="{Relationships}/table" Target="../tables/table1.xml"/></Relationships>""");
                    types.Append("""<Override PartName="/xl/tables/table1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml"/>""");
                    xml.Append("""<tableParts count="1"><tablePart r:id="rIdTable"/></tableParts>""");
                }

                xml.Append("</worksheet>");
                Entry(zip, $"xl/worksheets/sheet{number}.xml", xml.ToString());
                types.Append(CultureInfo.InvariantCulture, $"""<Override PartName="/xl/worksheets/sheet{number}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
                workbookRelationships.Append(CultureInfo.InvariantCulture, $"""<Relationship Id="rIdSheet{number}" Type="{Relationships}/worksheet" Target="worksheets/sheet{number}.xml"/>""");
                sheetList.Append(CultureInfo.InvariantCulture, $"""<sheet name="{SecurityElement.Escape(sheetName)}" sheetId="{number}" r:id="rIdSheet{number}"/>""");
            }

            var names = name is { } defined ? $"""<definedNames><definedName name="{defined.Name}">{SecurityElement.Escape(defined.Reference)}</definedName></definedNames>""" : string.Empty;
            Entry(zip, "xl/workbook.xml", $"""<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="{Main}" xmlns:r="{Relationships}"><sheets>{sheetList}</sheets>{names}</workbook>""");
            Entry(zip, "xl/_rels/workbook.xml.rels", workbookRelationships.Append("</Relationships>").ToString());
            Entry(zip, "xl/styles.xml", $"""<?xml version="1.0" encoding="UTF-8"?><styleSheet xmlns="{Main}"><numFmts count="1"><numFmt numFmtId="164" formatCode="$#,##0"/></numFmts><fonts count="1"><font/></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellXfs count="4"><xf/><xf numFmtId="164" applyNumberFormat="1"/><xf numFmtId="9" applyNumberFormat="1"/><xf numFmtId="14" applyNumberFormat="1"/></cellXfs></styleSheet>""");
            Entry(zip, "_rels/.rels", $"""<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="{PackageRelationships}"><Relationship Id="rIdBook" Type="{Relationships}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Entry(zip, "[Content_Types].xml", types.Append("</Types>").ToString());
        }

        return buffer.ToArray();
    }

    private static void Entry(ZipArchive zip, string path, string xml)
    {
        using var stream = zip.CreateEntry(path).Open();
        var bytes = new UTF8Encoding(false).GetBytes(xml);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string Cell(object? value, int column, int row, bool money)
    {
        var reference = CellReference(column, row);
        switch (value)
        {
            case null:
                return string.Empty;
            case string text:
                return $"<c r=\"{reference}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(text)}</t></is></c>";
            case decimal number:
                return $"<c r=\"{reference}\" s=\"{(money ? 1 : 0)}\"><v>{number.ToString(CultureInfo.InvariantCulture)}</v></c>";
            case DateTime date:
                return $"<c r=\"{reference}\" s=\"3\"><v>{date.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>";
            case Formula formula:
                var body = SecurityElement.Escape(formula.Text.Replace("{row}", (row + 1).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
                var cached = formula.Cached is { } known ? $"<v>{known.ToString(CultureInfo.InvariantCulture)}</v>" : string.Empty;
                return $"<c r=\"{reference}\" s=\"{(money ? 1 : 2)}\"><f>{body}</f>{cached}</c>";
            default:
                throw new ArgumentException("Unsupported cell value.", nameof(value));
        }
    }

    private static string CellReference(int column, int row)
    {
        var letters = string.Empty;
        for (var n = column + 1; n > 0; n = (n - 1) / 26)
        {
            letters = (char)('A' + ((n - 1) % 26)) + letters;
        }

        return letters + (row + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, data.Length);
        png.Write(length);
        var body = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(body, 0);
        data.CopyTo(body, 4);
        png.Write(body);
        var crc = new byte[4];
        BigEndian(crc, 0, (int)Crc32(body));
        png.Write(crc);
    }

    private static void BigEndian(byte[] target, int offset, int value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private sealed record Formula(string Text, decimal? Cached);
}
