using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Artifacts;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// M12.1b in the editor (DEC-093): the Decisions tab writes corrections into the widget, the Artifacts tab lists and
/// previews what widgets keep, the card shows a badge, and the terminal lists artifact ids that open them.
/// </summary>
public sealed class ArtifactViewsTests : ClientTestContext
{
    private static readonly string Anchor = ArtifactHash.OfText("acme, line 2");

    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.Extract]);
    private readonly EditorSession _session;
    private readonly EditorNode _extract;

    public ArtifactViewsTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _extract = _model.AddNode("flowchemy.extract", 0, 0);
    }

    private static Inference Guess(string subject = "acme-md.client", InferenceStatus status = InferenceStatus.Inferred, double confidence = 0.6) =>
        new(subject, "value", $"What is {subject}?", "Acme Corp", "model:default")
        {
            Confidence = confidence,
            Anchor = Anchor,
            Status = status,
            Alternatives = [new InferenceAlternative("Acme", 0.4)],
            Evidence = [new InferenceEvidence("acme.md › line 2", "line 2: Client: Acme Corp")],
        };

    private void Decide(params Inference[] inferences) =>
        Api.Decisions.Add(new WidgetDecisionsDto(_extract.Id, "run-1", FakeNeuRailApi.Now, [.. inferences.Select(inference => new DecisionDto("a1", false, inference))]));

    private IRenderedComponent<DecisionsView> RenderDecisions() => Render<DecisionsView>(p => p.AddCascadingValue(_session));

    [Fact]
    public void Decisions_None_SaysWhereTheyComeFrom()
    {
        var cut = RenderDecisions();

        cut.WaitForAssertion(() => Assert.Contains("Widgets that guess", cut.Find("#decisions-empty").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Decisions_ListLowestConfidenceFirstAndCountTheUnsure()
    {
        Decide(Guess("acme-md.client", confidence: 0.9), Guess("acme-md.total", confidence: 0.3));

        var cut = RenderDecisions();

        cut.WaitForAssertion(() => Assert.Equal(["acme-md.total", "acme-md.client"], cut.FindAll("li.decision").Select(item => item.GetAttribute("data-subject"))));
        Assert.StartsWith("1 thing NeuRail wasn't sure about.", cut.Find("#decisions-summary").TextContent.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public void Decisions_Confirm_WritesTheCorrectionIntoTheWidget()
    {
        Decide(Guess());
        var cut = RenderDecisions();
        cut.WaitForElement("li.decision");

        cut.On("li.decision .confirm", each => each.Click());

        var correction = Assert.Single(NodeCorrections.Of(_extract));
        Assert.Equal(("acme-md.client", OverrideAction.Confirm, Anchor), (correction.Subject, correction.Action, correction.BasedOn));
        cut.WaitForAssertion(() => Assert.Equal("Next run: confirmed.", cut.Find(".pending").TextContent));
    }

    [Fact]
    public void Decisions_Edit_KeepsTheTypedValue()
    {
        Decide(Guess());
        var cut = RenderDecisions();
        cut.WaitForElement("li.decision");

        cut.On("li.decision .edit", each => each.Click());
        cut.On(".edit-value input", each => each.Input("Acme Incorporated"));
        cut.On(".edit-save", each => each.Click());

        var correction = Assert.Single(NodeCorrections.Of(_extract));
        Assert.Equal((OverrideAction.Edit, "Acme Incorporated"), (correction.Action, correction.Value));
    }

    [Fact]
    public void Decisions_Regenerate_KeepsTheHint()
    {
        Decide(Guess());
        var cut = RenderDecisions();
        cut.WaitForElement("li.decision");

        cut.On("li.decision .regenerate", each => each.Click());
        cut.On(".regenerate-hint input", each => each.Input("the signature block"));
        cut.On(".regenerate-save", each => each.Click());

        Assert.Equal((OverrideAction.Regenerate, "the signature block"), (NodeCorrections.Of(_extract)[0].Action, NodeCorrections.Of(_extract)[0].Hint));
    }

    [Fact]
    public void Decisions_RejectThenDrop_LeavesNoCorrection()
    {
        Decide(Guess());
        var cut = RenderDecisions();
        cut.WaitForElement("li.decision");

        cut.On("li.decision .reject", each => each.Click());
        Assert.Equal(OverrideAction.Reject, Assert.Single(NodeCorrections.Of(_extract)).Action);
        cut.WaitForElement("li.decision .drop");
        cut.On("li.decision .drop", each => each.Click());

        Assert.Empty(NodeCorrections.Of(_extract));
        Assert.Null(_extract.Properties["overrides"]);
    }

    [Fact]
    public void Decisions_Stale_ReattachMovesTheCorrectionToTheNewInput()
    {
        var old = new Override("acme-md.client", "value", OverrideAction.Edit, ArtifactHash.OfText("before")) { Value = "Acme Inc" };
        NodeCorrections.Set(_model, _extract, [old]);
        Decide(Guess(status: InferenceStatus.Stale) with { Correction = "Acme Inc" });
        var cut = RenderDecisions();
        cut.WaitForElement("li.decision");

        Assert.Contains("isn't applied", cut.Find(".pending").TextContent, StringComparison.Ordinal);
        cut.On("li.decision .reattach", each => each.Click());

        Assert.Equal(old with { BasedOn = Anchor }, Assert.Single(NodeCorrections.Of(_extract)));
    }

    [Fact]
    public void Decisions_CorrectionWithNoDecision_IsListedToDrop()
    {
        NodeCorrections.Set(_model, _extract, [new Override("gone-md.client", "value", OverrideAction.Confirm, Anchor)]);
        Decide(Guess());
        var cut = RenderDecisions();

        cut.WaitForAssertion(() => Assert.Contains("gone-md.client", cut.Find("#decisions-orphans").TextContent, StringComparison.Ordinal));
        cut.On("#decisions-orphans .drop", each => each.Click());

        Assert.Empty(NodeCorrections.Of(_extract));
    }

    [Fact]
    public void Decisions_Masked_CantChooseAnAlternative()
    {
        Api.Decisions.Add(new WidgetDecisionsDto(_extract.Id, "run-1", FakeNeuRailApi.Now, [new DecisionDto("a1", true, Guess() with { Answer = "••••" })]));

        var cut = RenderDecisions();

        cut.WaitForElement("li.decision");
        Assert.True(cut.Find("li.decision .choose button").HasAttribute("disabled"));
    }

    [Fact]
    public void Artifacts_SelectingOne_ShowsItsDetailAndPreview()
    {
        var facts = Artifact("f1", "acme-md", "inferences", "facts");
        Api.Artifacts.AddRange([facts, Artifact("s1", "acme-md", "sources", "parsed")]);
        Api.ArtifactContents["f1"] = new ArtifactContentDto("application/json", Text: """{"client":"Acme"}""");
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".artifact-row").Count));

        cut.On(".artifact-row[data-id='reports/extract/facts/acme-md@f1']", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("\"client\": \"Acme\"", cut.Find("#artifact-preview-text").TextContent, StringComparison.Ordinal));
        Assert.Contains("● new", cut.Find(".artifact-row.selected").TextContent, StringComparison.Ordinal);
        Assert.Equal("reports/extract/facts/acme-md@f1", cut.Find(".artifact-id").TextContent);
    }

    [Fact]
    public void Artifacts_TableKind_PreviewsAGrid()
    {
        Api.Artifacts.Add(Artifact("t1", "contracts", "inferences", "table"));
        Api.ArtifactContents["t1"] = new ArtifactContentDto("application/json", Text: """{"columns":[{"name":"client"}],"rows":[["Acme"],["Globex"]]}""");
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForElement(".artifact-row");
        cut.On(".artifact-row", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal(["Acme", "Globex"], cut.FindAll("#artifact-preview-table td").Select(cell => cell.TextContent)));
    }

    [Fact]
    public void Artifacts_PinAndSelectFromTheSession_AskTheServer()
    {
        Api.Artifacts.Add(Artifact("f1", "acme-md", "inferences", "facts"));
        _session.ArtifactsSelect = "reports/extract/facts/acme-md@f1";
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForElement("#artifact-detail");

        cut.On("#artifact-detail .pin", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains($"PinArtifact {_session.ProjectId}|f1|True", Api.Calls));
    }

    [Fact]
    public void Artifacts_ByRun_ListsWhatThatRunUsed()
    {
        Api.Artifacts.AddRange([Artifact("f1", "acme-md", "inferences", "facts") with { LastRunId = "run-2" }, Artifact("f2", "globex-md", "inferences", "facts") with { LastRunId = "run-1" }]);
        Api.ArtifactRuns.AddRange([new ArtifactRunDto("run-2", FakeNeuRailApi.Now, 0, 1, 0), new ArtifactRunDto("run-1", FakeNeuRailApi.Now, 0, 0, 1)]);
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".artifact-row").Count));

        cut.On(_ => cut.FindComponent<MudBlazor.MudToggleGroup<ArtifactsView.Lens>>().Instance.ValueChanged.InvokeAsync(ArtifactsView.Lens.Run));

        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".artifact-row")));
        Assert.Contains($"GetArtifacts {_session.ProjectId}|main||run-2", Api.Calls);
    }

    [Fact]
    public void NodeCard_ArtifactsAndCorrections_ShowABadgeThatOpensThem()
    {
        (string? Widget, string? Artifact) shown = default;
        _session.ShowArtifacts = (widget, artifact) =>
        {
            shown = (widget, artifact);
            return Task.CompletedTask;
        };
        NodeCorrections.Set(_model, _extract, [new Override("acme-md.client", "value", OverrideAction.Confirm, Anchor)]);
        _session.SetArtifactCounts(new Dictionary<string, int> { [_extract.Id] = 3 });

        var cut = Render<NodeCard>(p => p.Add(card => card.Node, _extract).AddCascadingValue(_session));
        cut.On(".artifact-badge", each => each.Click());

        Assert.Equal("▤ 3 ✎ 1", cut.Find(".artifact-badge").TextContent);
        // The badge's handler is async, so it can run after Click returns (the M17 flake pattern).
        cut.WaitForAssertion(() => Assert.Equal((_extract.Id, null), shown));
        Assert.DoesNotContain("Corrections", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void NodeCard_NothingKept_ShowsNoBadge()
    {
        var cut = Render<NodeCard>(p => p.Add(card => card.Node, _extract).AddCascadingValue(_session));

        Assert.Empty(cut.FindAll(".artifact-badge"));
    }

    [Fact]
    public void TerminalLine_ArtifactIds_ListUpToSixAndOpenTheArtifact()
    {
        string? opened = null;
        _session.ShowArtifacts = (_, artifact) =>
        {
            opened = artifact;
            return Task.CompletedTask;
        };
        var produced = string.Join('\n', Enumerable.Range(1, 8).Select(i => $"reports/extract/facts/doc-{i}@abcdef0{i}"));
        var entry = new ConsoleEntry(7, "extract", RunLevel.Info, "Extract · produced 8")
        {
            Kind = LineKind.Output,
            Details = new Dictionary<string, string> { [ArtifactTrace.Produced] = produced, [ArtifactTrace.Reused] = "reports/extract/sources/doc@1234abcd", ["other"] = "x" },
        };

        var cut = Render<TerminalLine>(p => p.Add(line => line.Entry, entry).AddCascadingValue(_session));

        var items = cut.FindAll(".artifact-lines li");
        Assert.Equal(1 + 6 + 1, items.Count);
        Assert.Contains("♻", items[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("… and 2 more", items[^1].TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll(".trace-details"));
        cut.On(screen => screen.FindAll(".artifact-link")[1].Click());
        Assert.Equal("reports/extract/facts/doc-1@abcdef01", opened);
    }

    [Fact]
    public void TerminalLine_Developer_ListsEveryIdAndTheOtherDetails()
    {
        var produced = string.Join('\n', Enumerable.Range(1, 8).Select(i => $"doc-{i}"));
        var entry = new ConsoleEntry(7, "extract", RunLevel.Info, "Extract · produced 8")
        {
            Kind = LineKind.Output,
            Details = new Dictionary<string, string> { [ArtifactTrace.Produced] = produced, [ArtifactTrace.Override] = "value/acme-md.client → confirmed", ["other"] = "x" },
        };

        var cut = Render<TerminalLine>(p => p.Add(line => line.Entry, entry).Add(line => line.Developer, true));

        Assert.Equal(9, cut.FindAll(".artifact-lines li").Count);
        Assert.Empty(cut.FindAll(".artifact-link")); // no session: plain ids
        Assert.Equal("x", cut.Find(".trace-detail pre").TextContent);
    }

    [Fact]
    public void Decisions_Filters_NarrowTheList()
    {
        Decide(Guess("acme-md.client"), Guess("acme-md.total", InferenceStatus.Confirmed) with { Kind = "total" });
        var cut = RenderDecisions();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("li.decision").Count));

        cut.On(_ => cut.FindComponents<MudBlazor.MudSelect<string>>()[1].Instance.ValueChanged.InvokeAsync("total"));
        cut.WaitForAssertion(() => Assert.Equal(["acme-md.total"], cut.FindAll("li.decision").Select(item => item.GetAttribute("data-subject"))));
        cut.On(_ => cut.FindComponents<MudBlazor.MudSelect<string>>()[1].Instance.ValueChanged.InvokeAsync(null));
        cut.On(_ => cut.FindComponent<MudBlazor.MudSelect<InferenceStatus?>>().Instance.ValueChanged.InvokeAsync(InferenceStatus.Inferred));
        cut.WaitForAssertion(() => Assert.Equal(["acme-md.client"], cut.FindAll("li.decision").Select(item => item.GetAttribute("data-subject"))));
        cut.On(_ => cut.FindComponents<MudBlazor.MudSelect<string>>()[0].Instance.ValueChanged.InvokeAsync("other"));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("li.decision")));
    }

    [Fact]
    public void Decisions_ChooseAnAlternative_KeepsItsValue()
    {
        Decide(Guess());
        RenderHosts();
        var cut = RenderDecisions();
        cut.WaitForElement("li.decision");

        cut.On("li.decision .choose button", each => each.Click());
        ClickMenuItem("Acme (40%)");

        var correction = Assert.Single(NodeCorrections.Of(_extract));
        Assert.Equal((OverrideAction.Choose, "Acme"), (correction.Action, correction.Value));
        cut.WaitForAssertion(() => Assert.Equal("Next run: \"Acme\".", cut.Find(".pending").TextContent));
    }

    [Fact]
    public void Decisions_PendingText_SaysWhatTheNextRunDoes()
    {
        Decide(Guess("acme-md.a"), Guess("acme-md.b", InferenceStatus.Overridden) with { Correction = "Acme Inc" }, Guess("acme-md.c", InferenceStatus.Confirmed));
        NodeCorrections.Set(_model, _extract,
        [
            new Override("acme-md.a", "value", OverrideAction.Regenerate, Anchor) { Hint = "page 2" },
            new Override("acme-md.b", "value", OverrideAction.Edit, Anchor) { Value = "Acme Inc" },
        ]);
        var cut = RenderDecisions();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("li.decision").Count));

        var pending = cut.FindAll("li.decision").ToDictionary(item => item.GetAttribute("data-subject")!, item => item.QuerySelector(".pending")?.TextContent);

        Assert.Equal("Next run: asked again: \"page 2\".", pending["acme-md.a"]);
        Assert.Null(pending["acme-md.b"]); // what ran
        Assert.Equal("Your correction was dropped: the next run uses what was found.", pending["acme-md.c"]);
    }

    [Fact]
    public void Decisions_EditMasked_StartsEmptyAndHidesTheValue()
    {
        Api.Decisions.Add(new WidgetDecisionsDto(_extract.Id, "run-1", FakeNeuRailApi.Now, [new DecisionDto("a1", true, Guess() with { Answer = "••••" })]));
        var cut = RenderDecisions();
        cut.WaitForElement("li.decision");

        cut.On("li.decision .edit", each => each.Click());
        Assert.Equal(string.Empty, cut.Find(".edit-value input").GetAttribute("value") ?? string.Empty);
        cut.On(".edit-value input", each => each.Input("secret"));
        cut.On(".edit-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Equal("Next run: your value.", cut.Find(".pending").TextContent));
    }

    [Fact]
    public void Decisions_ServerError_IsShown()
    {
        Api.FailWith(nameof(IEditorApi.GetDecisionsAsync), new ApiException("The server is busy.", 503));

        var cut = RenderDecisions();

        cut.WaitForAssertion(() => Assert.Equal("The server is busy.", cut.Find("#decisions-error").TextContent.Trim()));
    }

    [Fact]
    public void Decisions_ARunEnds_TheyLoadAgain()
    {
        var cut = RenderDecisions();
        cut.WaitForElement("#decisions-empty");
        Decide(Guess());

        cut.On(_ => _session.SetArtifactCounts(new Dictionary<string, int>(), ranAgain: true));

        cut.WaitForElement("li.decision");
    }

    [Fact]
    public void Artifacts_BySource_GroupsWhatWasMadeAboutEachFile()
    {
        Api.Artifacts.AddRange([Artifact("s1", "acme-md", "sources", "parsed"), Artifact("f1", "acme-md.client", "inferences", "facts"), Artifact("g1", "globex-md", "inferences", "facts")]);
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".artifact-row").Count));

        cut.On(_ => cut.FindComponent<MudBlazor.MudToggleGroup<ArtifactsView.Lens>>().Instance.ValueChanged.InvokeAsync(ArtifactsView.Lens.Source));

        cut.WaitForAssertion(() => Assert.Equal(["s1", "f1"], cut.FindAll(".artifact-row").Select(row => row.GetAttribute("data-id")!.Split('@')[1])));
        Assert.Single(cut.FindAll(".nested"));
    }

    [Fact]
    public void Artifacts_Compare_ShowsTheLineDiff()
    {
        var older = Artifact("v1", "acme-md", "inferences", "facts");
        var newer = Artifact("v2", "acme-md", "inferences", "facts");
        Api.Artifacts.Add(newer);
        Api.ArtifactDetails["v2"] = new ArtifactDetailDto(newer, "flowchemy.extract@1", [newer, older], [new ArtifactUseDto("run-1", $"{_extract.Id}#2", "produced", FakeNeuRailApi.Now)]);
        Api.ArtifactContents["v2"] = new ArtifactContentDto("application/json", Text: """{"a":2}""");
        Api.ArtifactContents["v1"] = new ArtifactContentDto("application/json", Text: """{"a":1}""");
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForElement(".artifact-row");
        cut.On(".artifact-row", each => each.Click());
        cut.WaitForElement("#artifact-versions");

        Assert.Contains("(item 2)", cut.Find("#artifact-uses").TextContent, StringComparison.Ordinal);
        cut.On(screen => screen.FindAll("#artifact-versions .compare")[1].Click());

        cut.WaitForAssertion(() => Assert.Equal(["same", "removed", "added", "same"], cut.FindAll("#artifact-diff .line").Select(line => line.ClassList[1])));
    }

    [Fact]
    public void Artifacts_CompareWithoutText_SaysWhy()
    {
        var newer = Artifact("v2", "acme-md", "inferences", "facts");
        var older = Artifact("v1", "acme-md", "inferences", "facts");
        Api.Artifacts.Add(newer);
        Api.ArtifactDetails["v2"] = new ArtifactDetailDto(newer, "flowchemy.extract@1", [newer, older], []);
        Api.ArtifactContents["v2"] = new ArtifactContentDto("application/json", Text: "{}");
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForElement(".artifact-row");
        cut.On(".artifact-row", each => each.Click());

        cut.WaitForElement("#artifact-versions .compare");
        cut.On(screen => screen.FindAll("#artifact-versions .compare")[1].Click());

        cut.WaitForAssertion(() => Assert.Contains("Not found.", cut.Find("#artifact-detail").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Artifacts_Image_IsShownAsAnImage()
    {
        Api.Artifacts.Add(Artifact("p1", "chart", "renders", "preview") with { MediaType = "image/svg+xml" });
        Api.ArtifactContents["p1"] = new ArtifactContentDto("application/octet-stream", Bytes: "<svg/>"u8.ToArray());
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));

        cut.WaitForElement(".artifact-row");
        cut.On(".artifact-row", each => each.Click());

        cut.WaitForAssertion(() => Assert.StartsWith("data:image/svg+xml;base64,", cut.Find("#artifact-preview-image").GetAttribute("src"), StringComparison.Ordinal));
    }

    [Fact]
    public void Artifacts_Refused_SaysWhyAndOtherKindsHaveNoPreview()
    {
        Api.Artifacts.AddRange([Artifact("c1", "acme-md", "inferences", "facts") with { Sensitivity = "Confidential" }, Artifact("z1", "deck", "packages", "zip") with { MediaType = "application/zip" }]);
        Api.ArtifactContents["c1"] = new ArtifactContentDto("application/octet-stream", Problem: "This artifact was made from Confidential data, so it isn't previewed.");
        Api.ArtifactContents["z1"] = new ArtifactContentDto("application/octet-stream", Bytes: [1, 2]);
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".artifact-row").Count));

        cut.On(".artifact-row[data-id$='@c1']", each => each.Click());
        cut.WaitForAssertion(() => Assert.Contains("Confidential data", cut.Find("#artifact-preview-problem").TextContent, StringComparison.Ordinal));
        Assert.Contains("Confidential", cut.Find(".meta").TextContent, StringComparison.Ordinal);
        cut.On(".artifact-row[data-id$='@z1']", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("No preview for this kind of file.", cut.Find("#artifact-detail").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Artifacts_File_OffersItsDownloadOthersDont()
    {
        // DEC-099: files widgets make are downloaded whole; other artifacts only preview.
        Api.Artifacts.AddRange([Artifact("d1", "steering-q3", "files", "deck") with { MediaType = "application/vnd.openxmlformats-officedocument.presentationml.presentation" }, Artifact("r1", "summary", "renders", "preview")]);
        Api.ArtifactContents["d1"] = new ArtifactContentDto("application/octet-stream", Bytes: [0x50, 0x4b]);
        Api.ArtifactContents["r1"] = new ArtifactContentDto("application/json", Text: "{}");
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".artifact-row").Count));

        cut.On(".artifact-row[data-id$='@d1']", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal($"api/v1/projects/{_session.ProjectId}/artifacts/d1/download", cut.Find("#artifact-detail a.download").GetAttribute("href")));
        cut.On(".artifact-row[data-id$='@r1']", each => each.Click());

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#artifact-detail .download")));
    }

    [Fact]
    public void Artifacts_PlainTextAndBadJson_ShowAsText()
    {
        Api.Artifacts.AddRange([Artifact("t1", "notes", "renders", "notes") with { MediaType = "text/plain" }, Artifact("j1", "broken", "inferences", "facts")]);
        Api.ArtifactContents["t1"] = new ArtifactContentDto("text/plain", Text: "hello");
        Api.ArtifactContents["j1"] = new ArtifactContentDto("application/json", Text: "{not json");
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".artifact-row").Count));

        cut.On(".artifact-row[data-id$='@t1']", each => each.Click());
        cut.WaitForAssertion(() => Assert.Equal("hello", cut.Find("#artifact-preview-text").TextContent));
        cut.On(".artifact-row[data-id$='@j1']", each => each.KeyDown("Enter"));

        cut.WaitForAssertion(() => Assert.Equal("{not json", cut.Find("#artifact-preview-text").TextContent));
    }

    [Fact]
    public void Artifacts_CopyId_PutsItOnTheClipboard()
    {
        Api.Artifacts.Add(Artifact("f1", "acme-md", "inferences", "facts"));
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForElement(".artifact-row");
        cut.On(".artifact-row", each => each.Click());

        cut.WaitForElement(".copy-id");
        cut.On(".copy-id", each => each.Click());

        JSInterop.VerifyInvoke("navigator.clipboard.writeText");
    }

    [Fact]
    public void Artifacts_Delete_OnConfirm_RemovesIt()
    {
        Api.Artifacts.Add(Artifact("f1", "acme-md", "inferences", "facts"));
        var dialogs = RenderHosts();
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForElement(".artifact-row");
        cut.On(".artifact-row", each => each.Click());

        cut.WaitForElement("#artifact-detail .delete");
        cut.On("#artifact-detail .delete", each => each.Click());
        dialogs.WaitForAssertion(() => Assert.Contains("Move reports/extract/facts/acme-md@f1 to the trash?", dialogs.Markup, StringComparison.Ordinal));
        ClickButton(dialogs, "Delete");

        cut.WaitForElement("#artifacts-empty");
        Assert.Contains($"DeleteArtifact {_session.ProjectId}|f1", Api.Calls);
    }

    [Fact]
    public void Artifacts_ServerError_IsShown()
    {
        Api.FailWith(nameof(IEditorApi.GetArtifactsAsync), new ApiException("The server is busy.", 503));

        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));

        cut.WaitForAssertion(() => Assert.Equal("The server is busy.", cut.Find("#artifacts-error").TextContent.Trim()));
    }

    [Fact]
    public void Artifacts_PinRefused_SaysWhy()
    {
        Api.Artifacts.Add(Artifact("f1", "acme-md", "inferences", "facts"));
        Api.FailWith(nameof(IEditorApi.PinArtifactAsync), new ApiException("Not found.", 404));
        var cut = Render<ArtifactsView>(p => p.AddCascadingValue(_session));
        cut.WaitForElement(".artifact-row");
        cut.On(".artifact-row", each => each.Click());

        cut.WaitForElement("#artifact-detail .pin");
        cut.On("#artifact-detail .pin", each => each.Click());

        cut.WaitForAssertion(() => Assert.Contains("Not found.", SnackbarMessages));
    }

    [Theory]
    [InlineData("reused", "♻ reused")]
    [InlineData("produced", "● new")]
    [InlineData("read", "↧ read")]
    [InlineData(null, "kept")]
    public void Chip_SaysHowTheLastRunUsedIt(string? role, string expected) =>
        Assert.Equal(expected, ArtifactsView.Chip(Artifact("x", "a", "inferences", "facts") with { LastRole = role }));

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(3 * 1024 * 1024, "3 MB")]
    public void SizeText_IsForPeople(long bytes, string expected) =>
        Assert.Equal(expected, ArtifactsView.SizeText(bytes).Replace(',', '.'));

    [Fact]
    public void TablePreview_NotATable_IsNull()
    {
        Assert.Null(ArtifactsView.TablePreview.From(JsonNode.Parse("""{"rows":[]}""")));
        Assert.Null(ArtifactsView.TablePreview.From(null));
        Assert.Equal(["1", ""], ArtifactsView.TablePreview.From(JsonNode.Parse("""{"columns":[{"name":"n"},{}],"rows":[[1, null], 5]}"""))!.Rows[0]);
    }

    private ArtifactDto Artifact(string id, string subject, string folder, string kind) =>
        new(id, $"reports/extract/{kind}/{subject}@{id}", ArtifactHash.OfText(id), folder, kind, subject, null, "application/json", 1234, null, "main", _extract.Id,
            FakeNeuRailApi.Now, FakeNeuRailApi.Now, false, 1, "run-1", "produced");
}
