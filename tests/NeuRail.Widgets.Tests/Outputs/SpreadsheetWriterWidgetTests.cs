using System.Text;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Outputs;
using NeuRail.Widgets.Tests.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Outputs;

/// <summary>Spreadsheet Writer (R2.14): .xlsx through the writer service, CSV in the widget, CSV-injection escaping, files kept in the workspace (DEC-099).</summary>
public sealed class SpreadsheetWriterWidgetTests
{
    private static readonly Table Summary = new(
        "Summary",
        [new("client", ColumnType.Text), new("Remaining", ColumnType.Number), new("ends", ColumnType.Date), new("late", ColumnType.YesNo)],
        [["Acme, Inc.", -20m, new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), true], ["=HYPERLINK(\"http://x\")", 1.5m, null, false], ["@SUM(A1)", null, null, null]]);

    private readonly MemoryArtifactStore _artifacts = new();
    private readonly RecordingWriter _writer = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_Csv_KeepsEscapedRfc4180TextAndLinksIt()
    {
        var harness = Harness(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.FileName = "reports/summary";
        }).WithInput(w => w.Tables, Summary);

        await harness.RunAsync(Token);

        var file = harness.Output(w => w.File)!;
        Assert.Equal(("summary.csv", "summary", ArtifactFolder.Files, (string?)null), (file.Name, file.Family, file.Artifact.Folder, file.Artifact.Qualifier));
        Assert.Equal(
            "\"client\",\"Remaining\",\"ends\",\"late\"\r\n\"Acme, Inc.\",\"-20\",\"2027-03-31\",\"yes\"\r\n\"'=HYPERLINK(\"\"http://x\"\")\",\"1.5\",\"\",\"no\"\r\n\"'@SUM(A1)\",\"\",\"\",\"\"\r\n",
            Text(file));
    }

    [Fact]
    public async Task Execute_ConfidentialColumns_AreMaskedAndTheFileIsConfidential()
    {
        var people = new Table(
            "People",
            [new("name", ColumnType.Text), new("email", ColumnType.Text) { Sensitivity = Sensitivity.Confidential }, new("salary", ColumnType.Number) { Sensitivity = Sensitivity.Confidential }],
            [["Ana", "ana@x.io", 90000m], ["Bo", null, null]]);
        var harness = Harness(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.FileName = "people";
        }).WithInput(w => w.Tables, people);

        await harness.RunAsync(Token);

        var file = harness.Output(w => w.File)!;
        Assert.Equal($"\"name\",\"email\",\"salary\"\r\n\"Ana\",\"{SensitivityHints.Mask}\",\"{SensitivityHints.Mask}\"\r\n\"Bo\",\"\",\"\"\r\n", Text(file));
        Assert.Equal(Sensitivity.Confidential, file.Sensitivity);
    }

    [Fact]
    public async Task Execute_CsvCellWithASemicolon_IsQuotedSoAnotherListSeparatorCantSplitOffAFormula()
    {
        var table = new Table("T", [new("name", ColumnType.Text)], [["ACME;=cmd|' /C calc'!A0"]]);
        var harness = Harness(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.FileName = "t";
        }).WithInput(w => w.Tables, table);

        await harness.RunAsync(Token);

        Assert.Equal("\"name\"\r\n\"ACME;=cmd|' /C calc'!A0\"\r\n", Text(harness.Output(w => w.File)!));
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
        var harness = Harness(w => w.Format = SpreadsheetFormat.Csv).WithInput(w => w.Tables, Summary);

        await harness.RunAsync(Token);

        Assert.Equal(Encoding.UTF8.GetPreamble(), _artifacts.Bytes(harness.Output(w => w.File)!)[..3]);
    }

    [Fact]
    public async Task Execute_Xlsx_WritesEveryTableEscapedThroughTheService()
    {
        var invoices = new Table("Invoices", [new("+client", ColumnType.Text)], [["-x"]]);
        var harness = Harness(w => w.FileName = "summary.xlsx").WithInput(w => w.Tables, Summary).WithInput(w => w.Tables, invoices);
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft };

        await harness.RunAsync(Token);

        Assert.Equal(["Summary", "Invoices"], _writer.Tables.Select(table => table.Name));
        Assert.Equal("'=HYPERLINK(\"http://x\")", _writer.Tables[0].Rows[1][0]);
        Assert.Equal(-20m, _writer.Tables[0].Rows[0][1]); // a negative number isn't text
        Assert.Equal(("'+client", "'-x"), (_writer.Tables[1].Columns[0].Name, (string?)_writer.Tables[1].Rows[0][0]));
        var file = harness.Output(w => w.File)!;
        Assert.Equal(("summary.xlsx", MediaTypes.Xlsx, "draft", "XLSX"), (file.Name, file.MediaType, file.Artifact.Qualifier, Text(file)));
    }

    [Fact]
    public async Task Execute_AHubAndARequest_SavesTheRowsItsAgentWorksOutAsOneMoreSheet()
    {
        var model = new ScriptedChatClient("""[{"department":"HR","people":3}]""");
        var harness = Harness(
            w =>
            {
                w.FileName = "staff.xlsx";
                w.Request = "The people in each department.";
            },
            model).WithInput(w => w.Hub, new HubValue { Agent = "Agent" }).WithInput(w => w.Tables, Summary);

        await harness.RunAsync(Token);

        Assert.Equal(["Summary", "Answer"], _writer.Tables.Select(table => table.Name));
        Assert.Equal(["HR", 3m], _writer.Tables[1].Rows.Single());
        Assert.Contains("The people in each department.", model.Requests.Single().Messages.Last().Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoTableAndNoHub_SaysWhatToLink()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => Harness().RunAsync(Token));

        Assert.Equal("Spreadsheet got no table.", exception.Message);
        Assert.Contains("link a Hub", exception.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoFileName_NamesTheFileAfterTheFirstTable()
    {
        var harness = Harness().WithInput(w => w.Tables, Summary);

        await harness.RunAsync(Token);

        Assert.Equal("summary.xlsx", harness.Output(w => w.File)!.Name);
    }

    [Fact]
    public async Task Execute_PlanPreview_KeepsNoFile()
    {
        var harness = Harness().WithInput(w => w.Tables, Summary);
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.False(harness.Context.TryGetOutput(harness.Widget.File, out _));
        Assert.Empty(_artifacts.Files);
    }

    [Fact]
    public async Task Execute_WorkspaceDeclinesTheFile_FailsWithFch6011()
    {
        var harness = Harness().WithInput(w => w.Tables, Summary);
        harness.Context.Artifacts = ArtifactStore.None;

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("couldn't keep it", failure.Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.FileNotKept, Assert.Single(harness.Context.Reported).Code);
    }

    [Fact]
    public async Task Execute_CsvWithTwoTables_Fails()
    {
        var harness = Harness(w => w.Format = SpreadsheetFormat.Csv).WithInput(w => w.Tables, Summary).WithInput(w => w.Tables, Summary);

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
        var issue = Assert.Single(new SpreadsheetWriterWidget { FileName = "summary.csv" }.Validate());

        Assert.Equal((IssueCodes.InvalidPropertyValue, "fileName"), (issue.Code, issue.Path));
    }

    [Fact]
    public void Validate_FileNameRightOrEmpty_IsFine()
    {
        Assert.Empty(new SpreadsheetWriterWidget { FileName = "summary.xlsx" }.Validate());
        Assert.Empty(new SpreadsheetWriterWidget().Validate());
    }

    [Fact]
    public void Widget_WithSettings_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<SpreadsheetWriterWidget>(w =>
        {
            w.Format = SpreadsheetFormat.Csv;
            w.FileName = "summary";
        });

    private string Text(FileLink file) => _artifacts.Text(file).TrimStart('\uFEFF');

    private WidgetTestHarness<SpreadsheetWriterWidget> Harness(Action<SpreadsheetWriterWidget>? configure = null, ScriptedChatClient? model = null)
    {
        var harness = new WidgetTestHarness<SpreadsheetWriterWidget>(configure, services =>
        {
            services.AddSingleton<ISpreadsheetWriter>(_writer);
            if (model is not null)
            {
                services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model));
            }
        });
        harness.Context.Artifacts = _artifacts;
        return model is null ? harness : harness.WithAgent(TestAgents.On("Local", "llama3.2"));
    }

    private sealed class RecordingWriter : ISpreadsheetWriter
    {
        public List<Table> Tables { get; } = [];

        public async Task WriteXlsxAsync(IReadOnlyList<Table> tables, Stream output, CancellationToken cancellationToken)
        {
            Tables.AddRange(tables);
            await output.WriteAsync("XLSX"u8.ToArray(), cancellationToken);
        }
    }
}
