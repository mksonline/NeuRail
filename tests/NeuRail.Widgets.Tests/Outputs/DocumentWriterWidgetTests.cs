using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Outputs;
using NeuRail.Widgets.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Outputs;

/// <summary>
/// Document Writer (R3.3): one plan from the linked values in link order, one family name for the chosen formats, never
/// overwriting, Markdown only in a draft, nothing saved in a plan preview, and renders kept and reused as artifacts.
/// </summary>
public sealed class DocumentWriterWidgetTests
{
    private static readonly Table Risks = new("Risks", [new("client", ColumnType.Text), new("value", ColumnType.Number)], [["Acme", 12000m], ["Bolt", 500m]]);

    private static readonly Chart Bars = new(new ChartSpec(ChartKind.Bar, "Value", "client", "value", ["Acme", "Bolt"], [new ChartSeries("value", [12000m, 500m])]), "<svg/>");

    private readonly FakeDocumentStores _stores = new();
    private readonly RecordingWriter _writer = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_AllFormats_SavesOneFamilyAndRendersOnePlanInLinkOrder()
    {
        var harness = Harness()
            .WithInput(w => w.Text, "# Renewal risks\n\nTwo **clients** renew.")
            .WithInput(w => w.Tables, Risks)
            .WithInput(w => w.Text, "See [the policy](https://example.com/p).")
            .WithInput(w => w.Charts, Bars);

        await harness.RunAsync(Token);

        Assert.Equal(["reports/renewal-risks.docx", "reports/renewal-risks.pdf", "reports/renewal-risks.md"], _stores.Added.Select(added => added.Path));
        Assert.Equal("reports/renewal-risks.docx", harness.Output(w => w.SavedPath));
        var plan = Assert.Single(_writer.Plans.Distinct());
        Assert.Equal("Q3 risks", plan.Title);
        Assert.Equal(
            [typeof(HeadingBlock), typeof(ParagraphBlock), typeof(TableBlock), typeof(ParagraphBlock), typeof(ChartBlock)],
            plan.Blocks.Select(block => block.GetType()));
        var markdown = _stores.Files["reports/renewal-risks.md"];
        Assert.StartsWith("# Q3 risks\n", markdown, StringComparison.Ordinal);
        Assert.Contains("[the policy](https://example.com/p)", markdown, StringComparison.Ordinal);
        Assert.Contains("| Acme | 12000 |", markdown, StringComparison.Ordinal);
        Assert.Equal("reports/renewal-risks.docx, reports/renewal-risks.pdf, reports/renewal-risks.md", Assert.Single(harness.Published).Title);
    }

    [Fact]
    public async Task Execute_AFileOfTheFamilyExists_NumbersTheWholeFamily()
    {
        _stores.Files["reports/renewal-risks.pdf"] = "old";
        var harness = Harness().WithInput(w => w.Text, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal(["reports/renewal-risks (2).docx", "reports/renewal-risks (2).pdf", "reports/renewal-risks (2).md"], _stores.Added.Select(added => added.Path));
        Assert.Equal("old", _stores.Files["reports/renewal-risks.pdf"]);
    }

    [Fact]
    public async Task Execute_ExistsAndStop_Fails()
    {
        _stores.Files["reports/renewal-risks.md"] = "old";
        var harness = Harness(w => w.IfExists = ExistingFile.Stop).WithInput(w => w.Text, "Hello");

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("or another file of its family already exists", failure.Message, StringComparison.Ordinal);
        Assert.Empty(_stores.Added);
    }

    [Fact]
    public async Task Draft_WritesMarkdownOnlyUnderADraftName()
    {
        var harness = Harness().WithInput(w => w.Text, "Hello");
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft };

        await harness.RunAsync(Token);

        Assert.Equal(["reports/renewal-risks.draft.md"], _stores.Added.Select(added => added.Path));
        Assert.Empty(_writer.Plans);
    }

    [Fact]
    public async Task PlanPreview_PublishesTheMarkdownAndSavesNothing()
    {
        var harness = Harness().WithInput(w => w.Text, "Hello");
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.Empty(_stores.Added);
        var published = Assert.Single(harness.Published);
        Assert.Equal("Plan preview: nothing saved", published.Title);
        Assert.Contains("Hello", (string)published.Value!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_SamePlanAgain_ReusesTheKeptRenders()
    {
        var store = new MemoryArtifactStore();
        var first = Harness();
        first.Context.Artifacts = store;
        first.WithInput(w => w.Text, "Hello");
        await first.RunAsync(Token);
        var renders = store.Puts.Count;

        var second = Harness();
        second.Context.Artifacts = store;
        second.WithInput(w => w.Text, "Hello");
        await second.RunAsync(Token);

        Assert.Equal(3, renders);
        Assert.Equal(3, store.Puts.Count);
        Assert.Equal(2, _writer.Plans.Count); // the second run rendered nothing
        Assert.All(store.Puts, put => Assert.Equal((ArtifactFolder.Renders, "renewal-risks"), (put.Folder, put.Subject)));
        Assert.Equal(6, _stores.Added.Count);
    }

    [Fact]
    public async Task Execute_AnswerWithCitations_ListsItsSources()
    {
        var answer = new Answer("Acme renews in March [1].", [new Citation(1, "Contracts", "acme.pdf", "Page 3", "renews")]);
        var harness = Harness(w => w.Markdown = true).WithInput(w => w.Answers, answer);

        await harness.RunAsync(Token);

        var markdown = _stores.Files["reports/renewal-risks.md"];
        Assert.Contains("**Sources**", markdown, StringComparison.Ordinal);
        Assert.Contains("- \\[1\\] Contracts/acme.pdf, Page 3", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_HtmlAndUnsafeLinks_AreLeftOutWithAWarning()
    {
        var harness = Harness(w => (w.Word, w.Pdf) = (false, false))
            .WithInput(w => w.Text, "<script>alert(1)</script>\n\nClick [here](javascript:alert(1)) ![logo](https://x.io/a.png)");

        await harness.RunAsync(Token);

        var markdown = _stores.Files["reports/renewal-risks.md"];
        Assert.DoesNotContain("script", markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript", markdown, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://x.io", markdown, StringComparison.Ordinal);
        var issue = Assert.Single(harness.Context.Reported);
        Assert.Equal(IssueCodes.ContentLeftOut, issue.Code);
        Assert.Contains("raw HTML", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_WriterNotes_AreReported()
    {
        _writer.Notes = ["2 characters the PDF fonts can't show"];
        var harness = Harness().WithInput(w => w.Text, "Hello");

        await harness.RunAsync(Token);

        Assert.Contains("2 characters the PDF fonts can't show", Assert.Single(harness.Context.Reported).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_Nothing_Fails() =>
        Assert.Contains("got nothing to write", (await Assert.ThrowsAsync<WidgetException>(() => Harness().RunAsync(Token))).Message, StringComparison.Ordinal);

    [Fact]
    public async Task Execute_TooManyParts_Fails()
    {
        var harness = Harness();
        for (var i = 0; i <= DocumentWriterWidget.MaxParts; i++)
        {
            harness.WithInput(w => w.Text, "x");
        }

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains($"at most {DocumentWriterWidget.MaxParts}", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("report.docx", "report")]
    [InlineData("a/report.PDF", "a/report")]
    [InlineData("report.md", "report")]
    [InlineData("report.v2", "report.v2")]
    [InlineData("report", "report")]
    public void Family_StripsAnExtensionItWrites(string saveAs, string family) =>
        Assert.Equal(family, DocumentWriterWidget.Family(saveAs));

    [Fact]
    public void Validate_NoFormatOrBadName_IsAnError()
    {
        var widget = new DocumentWriterWidget { Store = "$store:Reports", SaveAs = "x.", Word = false, Pdf = false, Markdown = false, Title = new string('t', 201) };

        Assert.Equal(["word", "title", "saveAs"], widget.Validate().Select(issue => issue.Path));
    }

    [Fact]
    public void RoundTrips() =>
        WidgetAssert.RoundTrips<DocumentWriterWidget>(w =>
        {
            w.Store = "$store:Reports";
            w.SaveAs = "reports/renewal-risks";
            w.Title = "Q3 risks";
            w.Word = false;
            w.Pdf = true;
            w.Markdown = false;
            w.IncludeCitations = false;
            w.IfExists = ExistingFile.Stop;
        });

    [Fact]
    public void Descriptor_HasADraftProfile() =>
        Assert.Equal("Markdown only", Core.Descriptors.WidgetDescriptor.Create(typeof(DocumentWriterWidget)).DraftProfile);

    private WidgetTestHarness<DocumentWriterWidget> Harness(Action<DocumentWriterWidget>? configure = null) =>
        new(
            w =>
            {
                w.Store = "$store:Reports";
                w.SaveAs = "reports/renewal-risks";
                w.Title = "Q3 risks";
                configure?.Invoke(w);
            },
            services => services.AddSingleton<IDocumentStores>(_stores).AddSingleton<IDocumentWriter>(_writer));

    private sealed class RecordingWriter : IDocumentWriter
    {
        public List<DocumentPlan> Plans { get; } = [];

        public IReadOnlyList<string> Notes { get; set; } = [];

        public async Task<IReadOnlyList<string>> WriteDocxAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken)
        {
            Plans.Add(plan);
            await output.WriteAsync("DOCX"u8.ToArray(), cancellationToken);
            return Notes;
        }

        public async Task<IReadOnlyList<string>> WritePdfAsync(DocumentPlan plan, Stream output, CancellationToken cancellationToken)
        {
            Plans.Add(plan);
            await output.WriteAsync("PDF"u8.ToArray(), cancellationToken);
            return Notes;
        }
    }
}
