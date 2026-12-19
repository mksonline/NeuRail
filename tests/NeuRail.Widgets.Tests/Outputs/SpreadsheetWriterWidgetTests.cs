using System.Text;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Outputs;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Outputs;

/// <summary>Spreadsheet Writer (R2.14): .xlsx through the writer service, CSV in the widget, CSV-injection escaping, Save to Store's rules.</summary>
public sealed class SpreadsheetWriterWidgetTests
{
    private static readonly Table Summary = new(
        "Summary",
        [new("client", ColumnType.Text), new("Remaining", ColumnType.Number), new("ends", ColumnType.Date), new("late", ColumnType.YesNo)],
        [["Acme, Inc.", -20m, new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), true], ["=HYPERLINK(\"http://x\")", 1.5m, null, false], ["@SUM(A1)", null, null, null]]);

    private readonly FakeDocumentStores _stores = new();
    private readonly RecordingWriter _writer = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_Csv_WritesEscapedRfc4180Text()
    {
        var harness = Harness(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.Path = "reports/summary";
        }).WithInput(w => w.Tables, Summary);

        await harness.RunAsync(Token);

        var (store, path, text) = Assert.Single(_stores.Added);
        Assert.Equal(("Reports", "reports/summary.csv"), (store, path));
        Assert.Equal(
            "\"client\",\"Remaining\",\"ends\",\"late\"\r\n\"Acme, Inc.\",\"-20\",\"2027-03-31\",\"yes\"\r\n\"'=HYPERLINK(\"\"http://x\"\")\",\"1.5\",\"\",\"no\"\r\n\"'@SUM(A1)\",\"\",\"\",\"\"\r\n",
            text);
        Assert.Equal("reports/summary.csv", harness.Output(w => w.SavedPath));
    }

    [Fact]
    public async Task Execute_ConfidentialColumns_AreMasked()
    {
        var people = new Table(
            "People",
            [new("name", ColumnType.Text), new("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }, new("salary", ColumnType.Number) { Sensitivity = Sensitivity.Confidential }],
            [["Ana", "ana@x.io", 90000m], ["Bo", null, null]]);
        var harness = Harness(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.Path = "people";
        }).WithInput(w => w.Tables, people);

        await harness.RunAsync(Token);

        var (_, _, text) = Assert.Single(_stores.Added);
        Assert.Equal($"\"name\",\"email\",\"salary\"\r\n\"Ana\",\"{SensitivityHints.Mask}\",\"{SensitivityHints.Mask}\"\r\n\"Bo\",\"\",\"\"\r\n", text);
    }

    [Fact]
    public async Task Execute_CsvCellWithASemicolon_IsQuotedSoAnotherListSeparatorCantSplitOffAFormula()
    {
        var table = new Table("T", [new("name", ColumnType.Text)], [["ACME;=cmd|' /C calc'!A0"]]);
        var harness = Harness(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.Path = "t";
        }).WithInput(w => w.Tables, table);

        await harness.RunAsync(Token);

        Assert.Equal("\"name\"\r\n\"ACME;=cmd|' /C calc'!A0\"\r\n", _stores.Added.Single().Text);
    }

    [Fact]
    public async Task Execute_ColumnNamesThatClashOnceEscaped_StayEscapedWithANumber()
    {
        var table = new Table("T", [new("=HYPERLINK(1)", ColumnType.Text), new("'=HYPERLINK(1)", ColumnType.Text)], [["a", "b"]]);
        var harness = Harness().WithInput(w => w.Tables, table);

        await harness.RunAsync(Token);

        Assert.Equal(["'=HYPERLINK(1)", "'=HYPERLINK(1) (2)"], _writer.Tables.Single().Columns.Select(column => column.Name));
    }

    [Fact]
    public async Task Execute_TooMuchTextOrTooManyTables_FailsBeforeWriting()
    {
        var big = new Table("Big", [new("text", ColumnType.Text)], [.. Enumerable.Range(0, 6_000).Select(_ => (IReadOnlyList<object?>)[new string('x', 4_000)])]);
        var tooBig = Harness().WithInput(w => w.Tables, big);
        var tooMany = Harness();
        for (var i = 0; i <= SpreadsheetWriterWidget.MaxTables; i++)
        {
            tooMany.WithInput(w => w.Tables, Summary);
        }

        var size = await Assert.ThrowsAsync<WidgetException>(() => tooBig.RunAsync(Token));
        var count = await Assert.ThrowsAsync<WidgetException>(() => tooMany.RunAsync(Token));

        Assert.Contains("MB of text", size.Message, StringComparison.Ordinal);
        Assert.Contains("at most", count.Message, StringComparison.Ordinal);
        Assert.Empty(_writer.Tables);
    }

    [Fact]
    public async Task Execute_Csv_StartsWithAByteOrderMarkForExcel()
    {
        var raw = new RawStores();
        var harness = new WidgetTestHarness<SpreadsheetWriterWidget>(
            w =>
            {
                w.Store = "$store:Reports";
                w.Path = "s.csv";
                w.Format = SpreadsheetFormat.Csv;
            },
            services => services.AddSingleton<IDocumentStores>(raw)).WithInput(w => w.Tables, Summary);

        await harness.RunAsync(Token);

        Assert.Equal(Encoding.UTF8.GetPreamble(), raw.Bytes![..3]);
    }

    [Fact]
    public async Task Execute_Xlsx_WritesEveryTableEscapedThroughTheService()
    {
        var invoices = new Table("Invoices", [new("+client", ColumnType.Text)], [["-x"]]);
        var harness = Harness(w => w.Path = "summary.xlsx").WithInput(w => w.Tables, Summary).WithInput(w => w.Tables, invoices);

        await harness.RunAsync(Token);

        Assert.Equal(["Summary", "Invoices"], _writer.Tables.Select(table => table.Name));
        Assert.Equal("'=HYPERLINK(\"http://x\")", _writer.Tables[0].Rows[1][0]);
        Assert.Equal(-20m, _writer.Tables[0].Rows[0][1]); // a negative number isn't text
        Assert.Equal(("'+client", "'-x"), (_writer.Tables[1].Columns[0].Name, (string?)_writer.Tables[1].Rows[0][0]));
        Assert.Equal(("summary.xlsx", "XLSX"), (_stores.Added.Single().Path, _stores.Added.Single().Text));
    }

    [Fact]
    public async Task Execute_FileExists_AddsANumberWithSaveToStoresRules()
    {
        _stores.Files["summary.xlsx"] = "old";
        var harness = Harness(w => w.Path = "summary.xlsx").WithInput(w => w.Tables, Summary);

        await harness.RunAsync(Token);

        Assert.Equal("summary (2).xlsx", harness.Output(w => w.SavedPath));
        Assert.Equal("old", _stores.Files["summary.xlsx"]);
    }

    [Fact]
    public async Task Execute_FileExistsAndStop_Fails()
    {
        _stores.Files["summary.xlsx"] = "old";
        var harness = Harness(w =>
        {
            w.Path = "summary.xlsx";
            w.IfExists = ExistingFile.Stop;
        }).WithInput(w => w.Tables, Summary);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("already exists", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_CsvWithTwoTables_Fails()
    {
        var harness = Harness(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.Path = "summary";
        }).WithInput(w => w.Tables, Summary).WithInput(w => w.Tables, Summary);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("one table", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoTable_Fails() =>
        await Assert.ThrowsAsync<WidgetException>(() => Harness().RunAsync(Token));

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@x", "'@x")]
    [InlineData("\tx", "'\tx")]
    [InlineData("\rx", "'\rx")]
    [InlineData("a=1", "a=1")]
    [InlineData("", "")]
    public void Escape_Cell_DefusesFormulas(string text, string expected) =>
        Assert.Equal(expected, SpreadsheetWriterWidget.Escape(text));

    [Fact]
    public void Validate_WrongExtension_IsAnError()
    {
        var issue = Assert.Single(new SpreadsheetWriterWidget { Store = "$store:Reports", Path = "summary.csv" }.Validate());

        Assert.Equal((IssueCodes.InvalidPropertyValue, "path"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Validate_StoreAndPathRight_IsFine() =>
        Assert.Empty(new SpreadsheetWriterWidget { Store = "$store:Reports", Path = "out/summary.xlsx" }.Validate());

    [Fact]
    public void Widget_WithSettings_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<SpreadsheetWriterWidget>(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.Store = "$store:Reports";
            w.Path = "summary.csv";
            w.IfExists = ExistingFile.Stop;
        });

    private WidgetTestHarness<SpreadsheetWriterWidget> Harness(Action<SpreadsheetWriterWidget>? configure = null) =>
        new(
            w =>
            {
                w.Store = "$store:Reports";
                w.Path = "summary.xlsx";
                configure?.Invoke(w);
            },
            services => services.AddSingleton<IDocumentStores>(_stores).AddSingleton<ISpreadsheetWriter>(_writer));

    private sealed class RecordingWriter : ISpreadsheetWriter
    {
        public List<Table> Tables { get; } = [];

        public async Task WriteXlsxAsync(IReadOnlyList<Table> tables, Stream output, CancellationToken cancellationToken)
        {
            Tables.AddRange(tables);
            await output.WriteAsync("XLSX"u8.ToArray(), cancellationToken);
        }
    }

    private sealed class RawStores : IDocumentStores
    {
        public byte[]? Bytes { get; private set; }

        public Task<IReadOnlyList<StoreItem>> ListAsync(string store, string folder, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StoreItem>>([]);

        public Task<Stream> OpenReadAsync(string store, string path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public async Task AddAsync(string store, string path, Stream content, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            Bytes = copy.ToArray();
        }
    }
}
