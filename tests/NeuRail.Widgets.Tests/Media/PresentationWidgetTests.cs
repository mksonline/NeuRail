using System.Text.Json.Nodes;
using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Media;
using NeuRail.Widgets.Media.Presentation;
using NeuRail.Widgets.Tests.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>
/// Presentation, M13.1a (R3.4, R3.5): the storyboard read from a file or the input, each slide's DATA lines resolved to
/// one table with every FCH81xx check, guesses kept as decisions the user can correct, and tables kept as artifacts.
/// </summary>
public sealed class PresentationWidgetTests
{
    private const string Header = """
        PRESENTATION
        Title: Q3 update
        SOURCES
        Sales = Sales.xlsx
        Budget = Budget.xlsx

        """;

    private static readonly string[] SalesHeaders = ["Quarter", "Region Name", "Orders", "Revenue › Actual", "Revenue › Target", "Margin %"];

    private readonly FakeDocumentStores _stores = new();
    private readonly FakeWorkbookReader _reader = new();
    private readonly RecordingDocumentWriter _pdf = new();
    private readonly MemoryArtifactStore _artifacts = new();

    public PresentationWidgetTests()
    {
        _stores.Files["Q3/Sales.xlsx"] = "xlsx";
        _stores.Files["Q3/Budget.xlsx"] = "xlsx";
        _reader.Books["Sales.xlsx"] = Books.Sales();
        _reader.Books["Budget.xlsx"] = Books.Budget();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_OneSource_ProjectsTheColumnsWithTitleRowMergedHeadersAndTotalsLeftOut()
    {
        var harness = Run(Header + "SLIDE 1 – Opening\nSLIDE 2 – Revenue\nDATA: Sales › Orders: Quarter, Revenue › Actual, revenue > target\n");

        await harness.RunAsync(Token);

        var put = Assert.Single(_artifacts.Puts, draft => draft.Kind == "table");
        Assert.Equal(("slide-02", ArtifactFolder.Sources), (put.Subject, put.Folder));
        Assert.NotNull(put.Key);
        var table = JsonNode.Parse(put.Content.Span)!;
        Assert.Equal(["Quarter", "Revenue › Actual", "Revenue › Target"], table["columns"]!.AsArray().Select(column => column!["name"]!.GetValue<string>()));
        Assert.Equal(4, table["rows"]!.AsArray().Count);
        var warning = Assert.Single(harness.Context.Reported, issue => issue.Severity == IssueSeverity.Warning);
        Assert.Equal(IssueCodes.TotalsExcluded, warning.Code);
        Assert.Equal([IssueCodes.NotesGenerated, IssueCodes.NotesGenerated], harness.Context.Reported.Where(issue => issue.Severity == IssueSeverity.Info).Select(issue => issue.Code));
        Assert.Contains("Grand total", warning.Message, StringComparison.Ordinal);
        Assert.Equal("q3.pptx", harness.Output(w => w.DeckFile)!.Name);
        Assert.Equal("q3.pptx (2 slides)", Assert.Single(harness.Published).Title);
        Assert.Equal(["Sales › Orders: Quarter, Revenue › Actual, revenue › target"], harness.Output(w => w.Deck)!.Manifest.Slides[1].Sources);
    }

    [Fact]
    public async Task Execute_AHubAndARequest_BuildsTheDeckFromTheStoryboardItsAgentWrites()
    {
        var model = new ScriptedChatClient(Header + "SLIDE 1 – Opening\n");
        var harness = Harness(w => w.Request = "Three slides on the third quarter.", services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)))
            .WithAgent(TestAgents.On("Local", "llama3.2")).WithInput(w => w.Hub, new HubValue { Agent = "Agent" });

        await harness.RunAsync(Token);

        Assert.Equal("Q3 update", harness.Output(w => w.Deck)!.Manifest.Deck.Title);
        var asked = model.Requests.Single().Messages.Last().Text!;
        Assert.Contains("Three slides on the third quarter.", asked, StringComparison.Ordinal);
        Assert.Contains("PRESENTATION", asked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_StoryboardTextAndAHub_UsesTheTextAndAsksNoModel()
    {
        var model = new ScriptedChatClient();
        var harness = Harness(w => w.Request = "Unused: the storyboard is ready.", services => services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model)))
            .WithAgent(TestAgents.On("Local", "llama3.2")).WithInput(w => w.Hub, new HubValue { Agent = "Agent" }).WithInput(w => w.StoryboardText, Header + "SLIDE 1 – Opening\n");

        await harness.RunAsync(Token);

        Assert.Equal("Q3 update", harness.Output(w => w.Deck)!.Manifest.Deck.Title);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task Execute_NoOutputLinked_StillReadsTheLinkedStoryboardText()
    {
        // Regression (M13.4): the input was checked with IsLinked, which answers for outputs only, so with no output
        // linked the linked storyboard text was ignored and the widget looked for a storyboard file.
        var harness = Run(Header + "SLIDE 1 – Opening\n");
        harness.Context.LinkedOutputs = new HashSet<string>();

        await harness.RunAsync(Token);

        Assert.Equal("Q3 update", harness.Output(w => w.Deck)!.Manifest.Deck.Title);
    }

    [Fact]
    public async Task Execute_ClosestColumn_WarnsAndKeepsADecisionPerQuestion()
    {
        var harness = Run(Header + "SLIDE 1 – Regions\nDATA: Sales › Orders: Region, Actual\n");

        await harness.RunAsync(Token);

        Assert.Equal([IssueCodes.ColumnFuzzy, IssueCodes.ColumnFuzzy, IssueCodes.TotalsExcluded, IssueCodes.NotesGenerated], harness.Context.Reported.Select(issue => issue.Code));
        Assert.Contains("used \"Region Name\" for \"Region\"", harness.Context.Reported[0].Message, StringComparison.Ordinal);
        Assert.Equal(["slide-01.chart", "slide-01.sales-actual", "slide-01.sales-region"], _artifacts.Puts.Where(draft => draft.Folder == ArtifactFolder.Inferences).Select(draft => draft.Subject).Order());
    }

    [Fact]
    public async Task Execute_MisspelledColumn_IsAnErrorWithAHint()
    {
        var failure = await Assert.ThrowsAsync<WidgetException>(() => Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter, Revenue › Actul\n").RunAsync(Token));

        Assert.Contains("no column \"Revenue › Actul\"", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Did you mean \"Revenue › Actual\"?", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_SeveralErrors_StopsOnTheFirstAndCountsTheRest()
    {
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Nope › Orders: Quarter\nDATA: Sales › Missing: Quarter\nDATA: Sales › Orders: Zzz\n");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal([IssueCodes.SourceMissing, IssueCodes.ColumnMissing, IssueCodes.ColumnMissing], harness.Context.Reported.Select(issue => issue.Code));
        Assert.Contains("SOURCES has Sales, Budget", failure.Message, StringComparison.Ordinal);
        Assert.EndsWith("(2 more in the Issues tab.)", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Found: Orders", harness.Context.Reported[1].Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_artifacts.Puts, draft => draft.Kind == "table");
    }

    [Theory]
    [InlineData("Sales = Other.xlsx", "has no such file")]
    [InlineData("Sales = ../Q3/Sales.xlsx", "has no such file")]
    [InlineData("Sales = notes.txt", "isn't a workbook Presentation reads")]
    public async Task Execute_SourceFileNotUsable_IsFch8102(string line, string message)
    {
        _stores.Files["Q3/notes.txt"] = "text";
        var harness = Run($"PRESENTATION\nSOURCES\n{line}\nSLIDE 1 – A\nDATA: Sales › Orders: Quarter\n");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(IssueCodes.SourceFileMissing, Assert.Single(harness.Context.Reported).Code);
        Assert.Contains(message, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoSources_SaysSo() =>
        Assert.Contains(
            "the storyboard has no SOURCES",
            (await Assert.ThrowsAsync<WidgetException>(() => Run("SLIDE 1 – A\nDATA: Sales › Orders: Quarter\n").RunAsync(Token))).Message,
            StringComparison.Ordinal);

    [Fact]
    public async Task Execute_UncachedFormulaInAPickedColumn_IsFch8104()
    {
        _reader.Books["Sales.xlsx"] = Books.Sales(uncached: true);

        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter, Margin %\n");
        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("cell F8: value missing", failure.Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.FormulaUncached, harness.Context.Reported[0].Code);
    }

    [Fact]
    public async Task Execute_UncachedFormulaInAnotherColumn_IsIgnored()
    {
        _reader.Books["Sales.xlsx"] = Books.Sales(uncached: true);

        await Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter, Orders\n").RunAsync(Token);

        Assert.Single(_artifacts.Puts, draft => draft.Kind == "table");
    }

    [Fact]
    public async Task Execute_TwoSourcesWithMatchOn_AggregatesToTheKeyAndAlignsQuarterYears()
    {
        var harness = Run(Header + "SLIDE 1 – Spend\nDATA: Sales › Orders: Quarter, Revenue › Actual\nDATA: Budget › Budget: Quarter, Planned\nMATCH ON: Quarter\n");

        await harness.RunAsync(Token);

        var table = Table();
        Assert.Equal(["Quarter", "Revenue › Actual", "Planned"], table.Columns.Select(column => column.Name));
        Assert.Equal([["Q1", 400m, 75m], ["Q2", 420m, 75m]], table.Rows.Select(row => row.ToArray()));
        var unmatched = Assert.Single(harness.Context.Reported, issue => issue.Code == IssueCodes.JoinUnmatched);
        Assert.Contains("1 Budget row had no matching Quarter", unmatched.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_MatchOnWithTwoNames_JoinsDifferentlyNamedKeys()
    {
        _reader.Books["Budget.xlsx"] = Books.Book("Budget.xlsx", Books.Sheet("Budget", [["Period", "Planned"], ["Q1", 5m], ["Q2", 6m]]));

        await Run(Header + "SLIDE 1 – Spend\nDATA: Sales › Orders: Quarter, Orders\nDATA: Budget › Budget: Period, Planned\nMATCH ON: Quarter = Period\n").RunAsync(Token);

        Assert.Equal([["Q1", 40m, 5m], ["Q2", 40m, 6m]], Table().Rows.Select(row => row.ToArray()));
    }

    [Fact]
    public async Task Execute_MatchOnMissing_IsAnError()
    {
        var failure = await Assert.ThrowsAsync<WidgetException>(() =>
            Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter, Orders\nDATA: Budget › Budget: Quarter, Planned\nMATCH ON: Month\n").RunAsync(Token));

        Assert.Contains("MATCH ON \"Month\" isn't a column of Sales", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_OneSharedColumnWithoutMatchOn_JoinsWithAWarningAndADecision()
    {
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter, Orders\nDATA: Budget › Budget: Quarter, Planned\n");

        await harness.RunAsync(Token);

        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.JoinInferred && issue.Severity == IssueSeverity.Warning);
        Assert.Equal(["slide-01", "slide-01.chart"], _artifacts.Puts.Where(draft => draft.Folder == ArtifactFolder.Inferences).Select(draft => draft.Subject).Order());
        Assert.Equal(2, Table().Rows.Count);
    }

    [Fact]
    public async Task Execute_NoSharedColumnWithoutMatchOn_IsAnError()
    {
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Region Name, Orders\nDATA: Budget › Budget: Workstream, Planned\n");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(IssueCodes.JoinInferred, Assert.Single(harness.Context.Reported, issue => issue.Severity == IssueSeverity.Error).Code);
        Assert.Contains("without MATCH ON", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_RatesJoined_AreAveragedWithWeightsNotSummed()
    {
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter, Orders, Margin %\nDATA: Budget › Budget: Quarter, Planned\nMATCH ON: Quarter\n");

        await harness.RunAsync(Token);

        // Q1: (10 × 0.2 + 30 × 0.4) / 40 = 0.35; Q2: (20 × 0.3 + 20 × 0.5) / 40 = 0.4.
        Assert.Equal([0.35m, 0.4m], Table().Rows.Select(row => (decimal)row[2]!));
        Assert.Contains("weighted by Orders", Assert.Single(harness.Context.Reported, issue => issue.Code == IssueCodes.RateWeighted).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ExcelTableAndDefinedName_AreSheetsToo()
    {
        await Run(Header + "SLIDE 1 – A\nDATA: Budget › BudgetTable: Workstream, Planned\nSLIDE 2 – B\nDATA: Budget › Plan: Quarter\n").RunAsync(Token);

        var tables = _artifacts.Puts.Where(draft => draft.Kind == "table").Select(draft => JsonNode.Parse(draft.Content.Span)!).ToList();
        Assert.Equal(6, tables[0]["rows"]!.AsArray().Count);
        Assert.Equal("Quarter", tables[1]["columns"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(1, _reader.Reads);
    }

    [Fact]
    public async Task Execute_Csv_ReadsItsOnlySheetWhateverTheName()
    {
        _stores.Files["Q3/People.csv"] = "csv";
        _reader.Books["People.csv"] = Books.Book("People.csv", Books.Sheet("People", [["Name", "Age"], ["Ana", 31m]]));

        await Run("PRESENTATION\nSOURCES\nPeople = People.csv\nSLIDE 1 – A\nDATA: People › Data: Name, Age\n").RunAsync(Token);

        Assert.Equal([["Ana", 31m]], Table().Rows.Select(row => row.ToArray()));
    }

    [Fact]
    public async Task Execute_CorrectionChoosesAnotherColumn_UsesItAndTracesIt()
    {
        var correction = new Override("slide-01.sales-region", "column-match", OverrideAction.Choose, Anchor("Region")) { Value = "Quarter" };
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Region, Orders\n", w => w.Overrides = [correction]);

        await harness.RunAsync(Token);

        Assert.Equal(["Quarter", "Orders"], Table().Columns.Select(column => column.Name));
        Assert.DoesNotContain(harness.Context.Reported, issue => issue.Code == IssueCodes.ColumnFuzzy);
        Assert.Single(harness.Traces);
    }

    [Fact]
    public async Task Execute_CorrectionConfirms_SilencesTheWarning()
    {
        var correction = new Override("slide-01.sales-region", "column-match", OverrideAction.Confirm, Anchor("Region"));
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Region\n", w => w.Overrides = [correction]);

        await harness.RunAsync(Token);

        Assert.Equal(["Region Name"], Table().Columns.Select(column => column.Name));
        Assert.DoesNotContain(harness.Context.Reported, issue => issue.Code == IssueCodes.ColumnFuzzy);
    }

    [Fact]
    public async Task Execute_CorrectionRejects_StopsTheRun()
    {
        var correction = new Override("slide-01.sales-region", "column-match", OverrideAction.Reject, Anchor("Region"));
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Region\n", w => w.Overrides = [correction]);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(IssueCodes.RejectedGuess, harness.Context.Reported[0].Code);
        Assert.Contains("you rejected the guess", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_StaleAndOrphanCorrections_AreFch6006AndNotApplied()
    {
        Override[] corrections =
        [
            new("slide-01.sales-region", "column-match", OverrideAction.Choose, "old-anchor") { Value = "Quarter" },
            new("slide-09.gone", "column-match", OverrideAction.Confirm, "x"),
        ];
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Region\n", w => w.Overrides = corrections);

        await harness.RunAsync(Token);

        Assert.Equal(["Region Name"], Table().Columns.Select(column => column.Name));
        var stale = Assert.Single(harness.Context.Reported, issue => issue.Code == IssueCodes.StaleCorrection);
        Assert.StartsWith("2 corrections of yours no longer apply", stale.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_StoryboardFile_IsReadFromTheFolder()
    {
        _stores.Files["Q3/storyboard.md"] = Header + "SLIDE 1 – A\n";

        var harness = Harness(w => w.Storyboard = "Storyboard.MD");
        await harness.RunAsync(Token);

        Assert.Equal("q3.pptx (1 slide)", Assert.Single(harness.Published).Title);
    }

    [Fact]
    public async Task Execute_StoryboardDocx_IsReadThroughTheStoryboardReader()
    {
        _stores.Files["Q3/board.docx"] = "docx";
        var docx = new FakeStoryboardReader("PRESENTATION\nSLIDE 1 – From Word\n");

        var harness = Harness(w => w.Storyboard = "board.docx", services => services.AddSingleton<IStoryboardFileReader>(docx));
        await harness.RunAsync(Token);

        Assert.Contains("From Word", (string)Assert.Single(harness.Published).Value!, StringComparison.Ordinal);
        Assert.Equal("board.docx", docx.FileName);
    }

    [Fact]
    public async Task Execute_StoryboardTooLarge_Fails()
    {
        _stores.Files["Q3/big.txt"] = new string('x', PresentationWidget.MaxStoryboardBytes + 1);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => Harness(w => w.Storyboard = "big.txt").RunAsync(Token));

        Assert.Contains("larger than 20 MB", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true, "both a storyboard file and storyboard text")]
    [InlineData(false, false, "has no storyboard")]
    public async Task Execute_StoryboardFileAndTextBothOrNeither_IsFch8003(bool file, bool text, string message)
    {
        var harness = Harness(w => w.Storyboard = file ? "storyboard.txt" : null);
        if (text)
        {
            harness.WithInput(w => w.StoryboardText, "SLIDE 1 – A");
        }

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains(message, failure.Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.StoryboardMissing, Assert.Single(harness.Context.Reported).Code);
    }

    [Fact]
    public async Task Execute_StoryboardFileMissing_IsFch8003()
    {
        var harness = Harness(w => w.Storyboard = "nope.txt");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("no storyboard \"nope.txt\"", failure.Message, StringComparison.Ordinal);
        Assert.Equal(IssueCodes.StoryboardMissing, Assert.Single(harness.Context.Reported).Code);
    }

    [Fact]
    public async Task Execute_VideoStoryboard_IsAnError()
    {
        var failure = await Assert.ThrowsAsync<WidgetException>(() => Run("VIDEO\nSLIDE 1\nSHOW: bars\n").RunAsync(Token));

        Assert.Contains("This is a VIDEO storyboard", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_GrammarErrors_StopBeforeAnyWorkbookIsRead()
    {
        var harness = Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter\nOPEN ITEMS: ask finance\n");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(IssueCodes.StoryboardOpenItems, harness.Context.Reported[0].Code);
        Assert.Contains("OPEN ITEMS", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, _reader.Reads);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(Header + "SLIDE 1 – A\nDATA: Sales › Orders: Quarter\n").RunAsync(cancelled.Token));
    }

    [Fact]
    public void Validate_BadFileTypesAndStore_AreReported()
    {
        var widget = new PresentationWidget
        {
            Store = "Steering",
            FileName = "deck.docx",
            Storyboard = "board.pdf",
            Template = "t.dotx",
            Logo = "logo.gif",
        };

        var issues = WidgetValidator.Validate(widget).ToList();

        Assert.Equal(["storyboard", "template", "logo", "store", "fileName"], issues.Select(issue => issue.Path));
        Assert.All(issues, issue => Assert.Equal(IssueSeverity.Error, issue.Severity));
    }

    [Fact]
    public void Validate_GoodSettings_HasNoIssues() =>
        Assert.Empty(WidgetValidator.Validate(new PresentationWidget { Store = "$store:Steering", FileName = "q3", Storyboard = "s.docx", Template = "c.potx", Logo = "l.png" }));

    [Fact]
    public void Properties_RoundTrip() =>
        WidgetAssert.RoundTrips<PresentationWidget>(w =>
        {
            w.Store = "$store:Steering";
            w.Folder = "Q3";
            w.Storyboard = "storyboard.docx";
            w.Template = "corporate.potx";
            w.Logo = "company_logo.png";
            w.FileName = "steering-q3";
            w.Handout = false;
            w.Floor = Sensitivity.Confidential;
            w.Overrides = [new Override("slide-03.sales-region", "column-match", OverrideAction.Choose, ArtifactHash.OfText("x")) { Value = "Region Name" }];
        });

    [Theory]
    [InlineData("Q3", "q3")]
    [InlineData(" q3 2026 ", "q3|2026")]
    [InlineData("2026-Q3", "q3|2026")]
    [InlineData("2026 Q3", "q3|2026")]
    [InlineData("Ontario  North", "ontario north")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Key_NormalizesQuartersAndSpaces(string? value, string? key) => Assert.Equal(key, SlideData.Key(value));

    [Fact]
    public void Key_NumbersAndDates_AreText()
    {
        Assert.Equal("12", SlideData.Key(12m));
        Assert.NotNull(SlideData.Key(new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    private static string Anchor(string column) => ArtifactHash.OfText(column + "\n" + string.Join("\n", SalesHeaders));

    private Table Table()
    {
        var content = JsonNode.Parse(Assert.Single(_artifacts.Puts, draft => draft.Kind == "table").Content.Span)!;
        var columns = content["columns"]!.AsArray().Select(column => new TableColumn(column!["name"]!.GetValue<string>(), Enum.Parse<ColumnType>(column["type"]!.GetValue<string>(), ignoreCase: true))).ToList();
        var rows = content["rows"]!.AsArray().Select(row => (IReadOnlyList<object?>)[.. row!.AsArray().Select(Value)]).ToList();
        return new Table("t", columns, rows);

        static object? Value(JsonNode? node) => node switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
            JsonValue value => value.GetValue<decimal>(),
            _ => node.ToJsonString(),
        };
    }

    private WidgetTestHarness<PresentationWidget> Run(string storyboard, Action<PresentationWidget>? configure = null) =>
        Harness(configure).WithInput(w => w.StoryboardText, storyboard);

    private WidgetTestHarness<PresentationWidget> Harness(Action<PresentationWidget>? configure = null, Action<IServiceCollection>? services = null)
    {
        var harness = new WidgetTestHarness<PresentationWidget>(
            w =>
            {
                w.Store = "$store:Steering";
                w.Folder = "Q3";
                w.FileName = "q3";
                configure?.Invoke(w);
            },
            collection =>
            {
                collection.AddSingleton<IDocumentStores>(_stores).AddSingleton<IWorkbookReader>(_reader).AddSingleton<IDeckWriter>(new FakeDeckWriter()).AddSingleton<IDocumentWriter>(_pdf);
                services?.Invoke(collection);
            });
        harness.Context.Artifacts = _artifacts;
        return harness;
    }

    private sealed class FakeStoryboardReader(string text) : IStoryboardFileReader
    {
        public string? FileName { get; private set; }

        public IReadOnlyList<string> Extensions { get; } = [".docx"];

        public Task<StoryboardFile> ReadAsync(Stream content, string fileName, CancellationToken cancellationToken)
        {
            FileName = fileName;
            return Task.FromResult(new StoryboardFile(text, []));
        }
    }
}
