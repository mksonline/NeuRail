using NeuRail.Core.Artifacts;
using NeuRail.Core.Data;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Data;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>
/// Extract's decisions (DEC-093, spec §7): each value is an inference kept with the run, and the user's corrections
/// (confirm, choose, edit, regenerate, reject) apply on the next run until the document behind them changes.
/// </summary>
public sealed class ExtractDecisionsTests
{
    private const string AcmeReply =
        """{"rows":[{"client":{"value":"Acme Corp","line":2},"valueCad":{"value":12000,"line":3},"endDate":{"value":null,"line":null}}]}""";

    private static readonly Document Acme = new("acme.md", "Service agreement\nClient: Acme Corp\nValue: CAD 12,000.00 or CAD 12,500.00 with tax\nEnds: soon");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_Values_KeepsOneDecisionPerValueWithItsEvidence()
    {
        var (harness, store) = Harness([Acme]);
        harness.ChatClients.ReplyWith(AcmeReply);

        await harness.RunAsync(Token);

        var draft = Assert.Single(store.Puts, put => put.Kind == Inferences.Kind);
        Assert.Equal((ArtifactFolder.Inferences, "acme-md"), (draft.Folder, draft.Subject));
        var decisions = Decisions(draft);
        Assert.Equal(3, decisions.Count);
        var client = decisions[0];
        Assert.Equal(("Acme Corp", "value", "model:llama3.2", InferenceStatus.Inferred), (client.Answer, client.Kind, client.Method, client.Status));
        Assert.Equal(0.9, client.Confidence);
        Assert.Equal("acme.md › line 2", Assert.Single(client.Evidence).Source);
        Assert.True(ArtifactHash.IsHash(client.Anchor));
        Assert.Contains(decisions[1].Alternatives, alternative => alternative.Value == "12500");
        var end = decisions[2];
        Assert.Equal((null, IssueCodes.EmptyCitedValues), (end.Answer, end.Warning));
        Assert.True(end.Confidence < 0.7);
    }

    [Fact]
    public async Task Execute_Edit_PutsYourValueInAndCitesIt()
    {
        var client = await FirstDecisionAsync(0);
        var (harness, _) = Harness([Acme], [Correct(client, OverrideAction.Edit, "Acme Incorporated")]);
        harness.ChatClients.ReplyWith(AcmeReply);

        await harness.RunAsync(Token);

        var table = harness.Output(w => w.Table)!;
        Assert.Equal("Acme Incorporated", table.Rows[0][1]);
        Assert.Equal("Your correction", table.Sources![0][1]!.Location);
        var trace = Assert.Single(harness.Traces, entry => entry.Kind == TraceKind.Decision);
        Assert.Equal("1 correction of yours applied", trace.Message);
    }

    [Fact]
    public async Task Execute_Choose_TakesTheAlternativeAsTheFieldsType()
    {
        var value = await FirstDecisionAsync(1);
        var (harness, store) = Harness([Acme], [Correct(value, OverrideAction.Choose, "12500")]);
        harness.ChatClients.ReplyWith(AcmeReply);

        await harness.RunAsync(Token);

        Assert.Equal(12500m, harness.Output(w => w.Table)!.Rows[0][2]);
        Assert.Equal(InferenceStatus.Overridden, Decisions(store.Puts.Single(put => put.Kind == Inferences.Kind))[1].Status);
    }

    [Fact]
    public async Task Execute_EditThatDoesntFitTheType_KeepsTheFoundValueAndSaysWhy()
    {
        var value = await FirstDecisionAsync(1);
        var (harness, _) = Harness([Acme], [Correct(value, OverrideAction.Edit, "twelve thousand")]);
        harness.ChatClients.ReplyWith(AcmeReply);

        await harness.RunAsync(Token);

        Assert.Equal(12000m, harness.Output(w => w.Table)!.Rows[0][2]);
        var issue = Assert.Single(harness.Context.Reported, reported => reported.Code == IssueCodes.InvalidPropertyValue);
        Assert.Contains("isn't a number", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_ConfirmEmpty_QuietsTheEmptyValueWarning()
    {
        var end = await FirstDecisionAsync(2);
        var (harness, _) = Harness([Acme], [Correct(end, OverrideAction.Confirm)]);
        harness.ChatClients.ReplyWith(AcmeReply);

        await harness.RunAsync(Token);

        Assert.DoesNotContain(harness.Context.Reported, issue => issue.Code == IssueCodes.EmptyCitedValues);
    }

    [Fact]
    public async Task Execute_SecondRun_ReusesTheFrozenAnswer()
    {
        var store = new MemoryArtifactStore();
        var (first, _) = Harness([Acme], store: store);
        first.ChatClients.ReplyWith(AcmeReply);
        await first.RunAsync(Token);

        var (second, _) = Harness([Acme], store: store);
        await second.RunAsync(Token);

        Assert.Empty(second.ChatClients.Sent);
        Assert.Equal("Acme Corp", second.Output(w => w.Table)!.Rows[0][1]);
    }

    [Fact]
    public async Task Execute_Regenerate_AsksAgainWithTheHint()
    {
        var store = new MemoryArtifactStore();
        var (first, _) = Harness([Acme], store: store);
        first.ChatClients.ReplyWith(AcmeReply);
        await first.RunAsync(Token);
        var end = Decisions(store.Puts.Single(put => put.Kind == Inferences.Kind))[2];

        var (second, _) = Harness([Acme], [Correct(end, OverrideAction.Regenerate) with { Hint = "the line that starts with Ends" }], store);
        second.ChatClients.ReplyWith(AcmeReply);
        await second.RunAsync(Token);

        var prompt = Assert.Single(second.ChatClients.Sent)[1].Text;
        Assert.Contains("The user asks you to look again at these fields:", prompt, StringComparison.Ordinal);
        Assert.Contains("endDate: the line that starts with Ends", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_Reject_StopsTheStepWithTheRejectedGuess()
    {
        var client = await FirstDecisionAsync(0);
        var (harness, store) = Harness([Acme], [Correct(client, OverrideAction.Reject)]);
        harness.ChatClients.ReplyWith(AcmeReply);

        var failure = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("You rejected 1 value Data found (client in acme.md)", failure.Message, StringComparison.Ordinal);
        Assert.Equal(IssueSeverity.Error, Assert.Single(harness.Context.Reported, issue => issue.Code == IssueCodes.RejectedGuess).Severity);
        Assert.Contains(store.Puts, put => put.Kind == Inferences.Kind); // the decisions are kept, so the tab can show them
    }

    [Fact]
    public async Task Execute_DocumentChanged_LeavesTheCorrectionStale()
    {
        var client = await FirstDecisionAsync(0);
        var changed = Acme with { Content = Acme.Content.Replace("Acme Corp", "Acme Corporation", StringComparison.Ordinal) };
        var (harness, store) = Harness([changed], [Correct(client, OverrideAction.Edit, "Acme Incorporated")]);
        harness.ChatClients.ReplyWith(AcmeReply.Replace("Acme Corp", "Acme Corporation", StringComparison.Ordinal));

        await harness.RunAsync(Token);

        Assert.Equal("Acme Corporation", harness.Output(w => w.Table)!.Rows[0][1]);
        Assert.Equal(InferenceStatus.Stale, Decisions(store.Puts.Single(put => put.Kind == Inferences.Kind))[0].Status);
        var issue = Assert.Single(harness.Context.Reported, reported => reported.Code == IssueCodes.StaleCorrection);
        Assert.Contains("1 correction of yours no longer applies", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Execute_CorrectionForAGoneDocument_IsReportedStale()
    {
        var gone = new Override("old-md.client", "value", OverrideAction.Confirm, ArtifactHash.OfText("old"));
        var (harness, _) = Harness([Acme], [gone]);
        harness.ChatClients.ReplyWith(AcmeReply);

        await harness.RunAsync(Token);

        Assert.Contains("old-md.client", Assert.Single(harness.Context.Reported, issue => issue.Code == IssueCodes.StaleCorrection).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Descriptor_Corrections_AreAnAdvancedOverridesProperty()
    {
        var property = WidgetDescriptorOf().Properties.Single(property => property.Id == "overrides");

        Assert.Equal((Editors.Overrides, PropertyGroup.Advanced), (property.Editor, property.Group));
    }

    [Fact]
    public void Bind_ThenCapture_RoundTripsTheCorrections() =>
        WidgetAssert.RoundTrips<ExtractWidget>(w =>
        {
            Configure(w);
            w.Overrides = [new Override("acme-md.client", "value", OverrideAction.Edit, ArtifactHash.OfText("x")) { Value = "Acme" }];
        });

    private static Core.Descriptors.WidgetDescriptor WidgetDescriptorOf() => Core.Descriptors.WidgetDescriptor.Create(typeof(ExtractWidget));

    // Runs Extract once on Acme and gives one of its decisions: 0 client, 1 valueCad, 2 endDate.
    private static async Task<Inference> FirstDecisionAsync(int index)
    {
        var (harness, store) = Harness([Acme]);
        harness.ChatClients.ReplyWith(AcmeReply);
        await harness.RunAsync(Token);
        return Decisions(store.Puts.Single(put => put.Kind == Inferences.Kind))[index];
    }

    private static Override Correct(Inference inference, OverrideAction action, string? value = null) =>
        new(inference.Subject, inference.Kind, action, inference.Anchor) { Value = value };

    private static IReadOnlyList<Inference> Decisions(ArtifactDraft draft) =>
        Inferences.Read(System.Text.Json.Nodes.JsonNode.Parse(draft.Content.Span));

    private static void Configure(ExtractWidget widget)
    {
        widget.Name = "Contracts";
        widget.Fields = new()
        {
            ["client"] = "text: the client's name",
            ["valueCad"] = "number: the contract's value in CAD",
            ["endDate"] = "date: when it ends",
        };
    }

    private static (WidgetTestHarness<ExtractWidget> Harness, MemoryArtifactStore Store) Harness(
        IReadOnlyList<Document> documents, IReadOnlyList<Override>? corrections = null, MemoryArtifactStore? store = null)
    {
        store ??= new MemoryArtifactStore();
        var harness = new WidgetTestHarness<ExtractWidget>(w =>
        {
            Configure(w);
            w.Overrides = corrections ?? [];
        }).WithAgent(TestAgents.On("Local Ollama", "llama3.2")).WithInput(w => w.Hub, new HubValue { Agent = "Agent" }).WithInput(w => w.Documents, documents);
        harness.Context.Artifacts = store;
        return (harness, store);
    }
}
