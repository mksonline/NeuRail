using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Rendering;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Outputs;
using NeuRail.Widgets.Tests.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Outputs;

/// <summary>
/// Document Writer (R3.3): one plan from the linked values in link order, one family name for the chosen formats, each file
/// kept in the workspace and linked (DEC-099), Markdown only in a draft, no file in a plan preview, and files reused.
/// </summary>
public sealed class DocumentWriterWidgetTests
{
    private static readonly Table Risks = new("Risks", [new("client", ColumnType.Text), new("value", ColumnType.Number)], [["Acme", 12000m], ["Bolt", 500m]]);

    private static readonly Chart Bars = new(new ChartSpec(ChartKind.Bar, "Value", "client", "value", ["Acme", "Bolt"], [new ChartSeries("value", [12000m, 500m])]), "<svg/>");

    private readonly MemoryArtifactStore _artifacts = new();
    private readonly RecordingDocumentWriter _writer = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_AllFormats_KeepsOneFamilyAndRendersOnePlanInLinkOrder()
    {
        var harness = Harness()
            .WithInput(w => w.Text, "# Renewal risks\n\nTwo **clients** renew.")
            .WithInput(w => w.Tables, Risks)
            .WithInput(w => w.Text, "See [the policy](https://example.com/p).")
            .WithInput(w => w.Charts, Bars);

        await harness.RunAsync(Token);

        Assert.Equal(["renewal-risks.docx", "renewal-risks.pdf", "renewal-risks.md"], _artifacts.Files.Select(FileLink.NameOf));
        Assert.Equal(
            ("renewal-risks.docx", "renewal-risks.pdf", "renewal-risks.md"),
            (harness.Output(w => w.WordFile)!.Name, harness.Output(w => w.PdfFile)!.Name, harness.Output(w => w.MarkdownFile)!.Name));
        Assert.All([harness.Output(w => w.WordFile)!, harness.Output(w => w.PdfFile)!], file => Assert.Equal("renewal-risks", file.Family));
        var plan = Assert.Single(_writer.Plans.Distinct());
        Assert.Equal("Q3 risks", plan.Title);
        Assert.Equal(
            [typeof(HeadingBlock), typeof(ParagraphBlock), typeof(TableBlock), typeof(ParagraphBlock), typeof(ChartBlock)],
            plan.Blocks.Select(block => block.GetType()));
        var markdown = Markdown(harness);
        Assert.StartsWith("# Q3 risks\n", markdown, StringComparison.Ordinal);
        Assert.Contains("[the policy](https://example.com/p)", markdown, StringComparison.Ordinal);
        Assert.Contains("| Acme | 12000 |", markdown, StringComparison.Ordinal);
        Assert.Equal("renewal-risks.docx, renewal-risks.pdf, renewal-risks.md", Assert.Single(harness.Published).Title);
    }

    [Fact]
    public async Task Execute_NoFileName_NamesTheFilesAfterTheTitle()
    {
        var harness = Harness(w => w.FileName = null).WithInput(w => w.Text, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal("q3-risks.docx", harness.Output(w => w.WordFile)!.Name);
    }

    [Fact]
    public async Task Execute_WorkspaceDeclinesTheFile_FailsWithFch6011()
    {
        var harness = Harness().WithInput(w => w.Text, "Hello");
        harness.Context.Artifacts = ArtifactStore.None;

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("couldn't keep it", failure.Message, StringComparison.Ordinal);
        Assert.Contains(harness.Context.Reported, issue => issue.Code == IssueCodes.FileNotKept);
    }

    [Fact]
    public async Task Draft_WritesMarkdownOnlyUnderADraftName()
    {
        var harness = Harness().WithInput(w => w.Text, "Hello");
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.Draft };

        await harness.RunAsync(Token);

        var file = harness.Output(w => w.MarkdownFile)!;
        Assert.Equal(("renewal-risks.md", "draft"), (file.Name, file.Artifact.Qualifier));
        Assert.Single(_artifacts.Files);
        Assert.False(harness.Context.TryGetOutput(harness.Widget.WordFile, out _));
        Assert.Empty(_writer.Plans);
    }

    [Fact]
    public async Task PlanPreview_PublishesTheMarkdownAndMakesNoFile()
    {
        var harness = Harness().WithInput(w => w.Text, "Hello");
        harness.Context.Run = harness.Context.Run with { Mode = RunMode.PlanPreview };

        await harness.RunAsync(Token);

        Assert.Empty(_artifacts.Files);
        var published = Assert.Single(harness.Published);
        Assert.Equal("Plan preview: no file made", published.Title);
        Assert.Contains("Hello", (string)published.Value!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_SamePlanAgain_ReusesTheKeptFiles()
    {
        var first = Harness().WithInput(w => w.Text, "Hello");
        await first.RunAsync(Token);
        var renders = _artifacts.Puts.Count;

        var second = Harness().WithInput(w => w.Text, "Hello");
        await second.RunAsync(Token);

        Assert.Equal(3, renders);
        Assert.Equal(3, _artifacts.Puts.Count);
        Assert.Equal(2, _writer.Plans.Count); // the second run rendered nothing
        Assert.All(_artifacts.Puts, put => Assert.Equal((ArtifactFolder.Files, "renewal-risks"), (put.Folder, put.Subject)));
        Assert.Equal(first.Output(w => w.PdfFile)!.Id, second.Output(w => w.PdfFile)!.Id);
    }

    [Fact]
    public async Task Execute_SamePlanUnderAnotherName_KeepsNewFiles()
    {
        await Harness().WithInput(w => w.Text, "Hello").RunAsync(Token);

        var renamed = Harness(w => w.FileName = "other").WithInput(w => w.Text, "Hello");
        await renamed.RunAsync(Token);

        Assert.Equal("other.pdf", renamed.Output(w => w.PdfFile)!.Name);
        Assert.Equal(6, _artifacts.Puts.Count);
    }

    [Fact]
    public async Task Execute_AnswerWithCitations_ListsItsSources()
    {
        var answer = new Answer("Acme renews in March [1].", [new Citation(1, "Contracts", "acme.pdf", "Page 3", "renews")]);
        var harness = Harness(w => w.Markdown = true).WithInput(w => w.Answers, answer);

        await harness.RunAsync(Token);

        var markdown = Markdown(harness);
        Assert.Contains("**Sources**", markdown, StringComparison.Ordinal);
        Assert.Contains("- \\[1\\] Contracts/acme.pdf, Page 3", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_HtmlAndUnsafeLinks_AreLeftOutWithAWarning()
    {
        var harness = Harness(w => (w.Word, w.Pdf) = (false, false))
            .WithInput(w => w.Text, "<script>alert(1)</script>\n\nClick [here](javascript:alert(1)) ![logo](https://x.io/a.png)");

        await harness.RunAsync(Token);

        var markdown = Markdown(harness);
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

    [Fact]
    public void Validate_NoFormatOrLongTitle_IsAnError()
    {
        var widget = new DocumentWriterWidget { Word = false, Pdf = false, Markdown = false, Title = new string('t', 201) };

        Assert.Equal(["title", "word"], WidgetValidator.Validate(widget).Select(issue => issue.Path));
    }

    [Fact]
    public void RoundTrips() =>
        WidgetAssert.RoundTrips<DocumentWriterWidget>(w =>
        {
            w.FileName = "renewal-risks";
            w.Title = "Q3 risks";
            w.Word = false;
            w.Pdf = true;
            w.Markdown = false;
            w.IncludeCitations = false;
        });

    [Fact]
    public async Task Execute_AHubAndARequest_WritesWhatItsAgentWritesFirstAndThenWhatIsLinked()
    {
        var model = new ScriptedChatClient("# Who is at risk\n\nAcme is the largest.");
        var harness = Harness(w => w.Request = "A short note on the risks.", model)
            .WithInput(w => w.Hub, new HubValue { Agent = "Agent" }).WithInput(w => w.Tables, Risks);

        await harness.RunAsync(Token);

        var markdown = Markdown(harness);
        Assert.True(markdown.IndexOf("Acme is the largest.", StringComparison.Ordinal) < markdown.IndexOf("| client", StringComparison.Ordinal));
        var asked = model.Requests.Single().Messages.Last().Text!;
        Assert.Contains("A short note on the risks.", asked, StringComparison.Ordinal);
        Assert.Contains("Write it in Markdown", asked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_NoHub_WritesWhatIsLinkedAndAsksNoModel()
    {
        var model = new ScriptedChatClient();
        var harness = Harness(w => w.Request = "Unused without a Hub.", model).WithInput(w => w.Tables, Risks);

        await harness.RunAsync(Token);

        Assert.Contains("| client", Markdown(harness), StringComparison.Ordinal);
        Assert.Empty(model.Requests);
    }

    [Fact]
    public void Descriptor_HasADraftProfile() =>
        Assert.Equal("Markdown only", Core.Descriptors.WidgetDescriptor.Create(typeof(DocumentWriterWidget)).DraftProfile);

    private string Markdown(WidgetTestHarness<DocumentWriterWidget> harness) => _artifacts.Text(harness.Output(w => w.MarkdownFile)!);

    private WidgetTestHarness<DocumentWriterWidget> Harness(Action<DocumentWriterWidget>? configure = null, ScriptedChatClient? model = null)
    {
        var harness = new WidgetTestHarness<DocumentWriterWidget>(
            w =>
            {
                w.FileName = "reports/renewal-risks";
                w.Title = "Q3 risks";
                configure?.Invoke(w);
            },
            services =>
            {
                services.AddSingleton<IDocumentWriter>(_writer);
                if (model is not null)
                {
                    services.AddSingleton<IChatClientProvider>(new FakeChatClientProvider(_ => model));
                }
            });
        harness.Context.Artifacts = _artifacts;
        return model is null ? harness : harness.WithAgent(TestAgents.On("Local", "llama3.2"));
    }
}
