using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Widgets.Media;
using NeuRail.Widgets.Media.Presentation;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Media;

/// <summary>
/// Presentation's planner through the widget (spec "Building charts and tables", "Layout and text"): pivots and their
/// appendix, pies with Other, plain tables, rates weighted in charts, agendas, text limits and other languages.
/// </summary>
public sealed class DeckPlannerTests
{
    private const string Header = "PRESENTATION\nSOURCES\nShop = Shop.xlsx\n\n";

    private readonly FakeDocumentStores _stores = new();
    private readonly FakeWorkbookReader _reader = new();
    private readonly FakeDeckWriter _writer = new();
    private readonly RecordingDocumentWriter _pdf = new();

    public DeckPlannerTests()
    {
        _stores.Files["Q3/Shop.xlsx"] = "xlsx";
        _reader.Books["Shop.xlsx"] = Shop();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_LargePivot_ShowsTheLargestAndAddsAnAppendix()
    {
        var harness = Run(Header + "SLIDE 1 – Sales\nCHART: Pivot table of Sales by Region and Product\nDATA: Shop › Sales: Region, Product, Sales\n");

        await harness.RunAsync(Token);

        var slides = _writer.Plan!.Slides;
        Assert.Equal(2, slides.Count);
        var table = Assert.IsType<TableBlock>(slides[0].Elements.Single(element => element.Id == "table1").Block);
        Assert.Equal(DeckChartKind.PivotTable, slides[0].Elements[0].Chart);
        Assert.Equal(ChartChooser.PivotRows + 1, table.Rows.Count); // the largest rows and a total
        Assert.Equal(("Appendix: Sales", DeckLayouts.Table), (slides[1].Title, slides[1].Layout));
        Assert.Equal(12 + 1, Assert.IsType<TableBlock>(slides[1].Elements[0].Block).Rows.Count);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.PivotCut);
        var manifest = harness.Output(w => w.Deck)!.Manifest;
        Assert.Equal(1, manifest.Slides[1].StoryboardSlide);
        Assert.Contains("Region 12: ", manifest.Slides[0].Notes.Display, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_PieWithManyParts_KeepsTheLargestAndOther()
    {
        var harness = Run(Header + "SLIDE 1 – Mix\nCHART: Pie chart of Sales by Region\nDATA: Shop › Sales: Region, Sales\n");

        await harness.RunAsync(Token);

        var chart = _writer.Plan!.Slides[0].Elements.Single(element => element.Id == "chart1");
        Assert.Equal(DeckChartKind.Pie, chart.Chart);
        var spec = Assert.IsType<ChartBlock>(chart.Block).Spec;
        Assert.Equal(ChartChooser.MaxPieParts, spec.Labels.Count);
        Assert.Equal("Other", spec.Labels[^1]);
        Assert.DoesNotContain(harness.Context.Reported, issue => issue.Code == IssueCodes.NumberMismatch);
    }

    [Fact]
    public async Task Execute_NoMeasure_ShowsATable()
    {
        var harness = Run(Header + "SLIDE 1 – Lines\nDATA: Shop › Sales: Region, Product\n");

        await harness.RunAsync(Token);

        var element = Assert.Single(_writer.Plan!.Slides[0].Elements);
        Assert.Equal("table1", element.Id);
        Assert.IsType<TableBlock>(element.Block);
        Assert.Equal("s01-table1", harness.Output(w => w.Deck)!.Manifest.Slides[0].Elements.Single(item => item.Id == "table1").Data);
    }

    [Fact]
    public async Task Execute_RateInAChart_IsWeightedByTheMeasureBeside()
    {
        var harness = Run(Header + "SLIDE 1 – Margin\nCHART: Clustered bars by Product\nDATA: Shop › Sales: Product, Sales, Margin %\n");

        await harness.RunAsync(Token);

        var spec = Assert.IsType<ChartBlock>(_writer.Plan!.Slides[0].Elements[0].Block).Spec;
        var margin = spec.Series.Single(series => series.Name == "Margin %");
        Assert.All(margin.Values, value => Assert.InRange(value!.Value, 0.1m, 0.5m));
    }

    [Fact]
    public async Task Execute_AgendaWithoutContent_ListsTheOtherSlides()
    {
        var harness = Run("PRESENTATION\nSLIDE 1 – Start\nLAYOUT: Title\nSLIDE 2 – Agenda\nLAYOUT: Agenda\nSLIDE 3 – Results\nSLIDE 4 – Next steps\n");

        await harness.RunAsync(Token);

        var points = Assert.IsType<ListBlock>(_writer.Plan!.Slides[1].Elements.Single(element => element.Id == "point1").Block);
        Assert.Equal(["Results", "Next steps"], points.Items.Select(item => item[0].Text));
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NotesGenerated && issue.Message.Contains("agenda", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_TooMuchText_ShortensWithWarnings()
    {
        var harness = Run("""
            PRESENTATION
            SLIDE 1 – Results
            KEY MESSAGE: Revenue grew in every region this quarter because the new partners, the price change and the summer campaign all landed together
            CONTENT:
            - One
            - Two
            - Three, with a clause, that runs long enough to need cutting before the last few words of it
            - Four
            - Five
            - Six
            """);

        await harness.RunAsync(Token);

        var slide = _writer.Plan!.Slides[0];
        Assert.True(slide.Title.Split(' ').Length <= SlideTextFitter.MaxHeadlineWords);
        var points = Assert.IsType<ListBlock>(slide.Elements.Single(element => element.Id == "point1").Block);
        Assert.Equal(SlideTextFitter.MaxBullets, points.Items.Count);
        Assert.Equal("Three, with a clause, that runs long enough to need cutting", points.Items[2][0].Text);
        Assert.Equal(3, harness.Context.Reported.Count(issue => issue.Code == IssueCodes.TextShortened));
        Assert.Equal(3, harness.Output(w => w.Deck)!.Manifest.Slides[0].Shortened!.Count);
    }

    [Fact]
    public async Task Execute_OtherLanguage_KeepsTheNotesAsWritten()
    {
        var harness = Run("PRESENTATION\nLanguage: fr-CA\nSLIDE 1 – Résultats\nSAY: Les ventes ont augmenté de 12 %.\n");

        await harness.RunAsync(Token);

        var notes = harness.Output(w => w.Deck)!.Manifest.Slides[0].Notes;
        Assert.Equal(notes.Display, notes.Spoken);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.NotesGenerated && issue.Message.Contains("fr-CA", StringComparison.Ordinal));
    }

    // Shop.xlsx: 12 regions × 9 products with Sales and a Margin % rate.
    private static Workbook Shop()
    {
        var rows = new List<object?[]> { new object?[] { "Region", "Product", "Sales", "Margin %" } };
        for (var r = 1; r <= 12; r++)
        {
            for (var p = 1; p <= 9; p++)
            {
                rows.Add([$"Region {r:00}", $"Product {p}", new Cell((decimal)(r * 100 + p * 7), "#,##0"), new Cell(0.1m + (0.03m * p), "0%")]);
            }
        }

        return Books.Book("Shop.xlsx", Books.Sheet("Sales", rows));
    }

    private WidgetTestHarness<PresentationWidget> Run(string storyboard)
    {
        var harness = new WidgetTestHarness<PresentationWidget>(
            w =>
            {
                w.Store = "$store:Shop";
                w.Folder = "Q3";
                w.SaveAs = "deck.pptx";
            },
            collection => collection.AddSingleton<IDocumentStores>(_stores).AddSingleton<IWorkbookReader>(_reader).AddSingleton<IDeckWriter>(_writer).AddSingleton<IDocumentWriter>(_pdf));
        harness.Context.Artifacts = new MemoryArtifactStore();
        return harness.WithInput(w => w.StoryboardText, storyboard);
    }
}
