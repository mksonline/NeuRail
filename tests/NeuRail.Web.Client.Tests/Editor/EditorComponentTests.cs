using System.Text.Json.Nodes;
using Bunit;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;
using Microsoft.AspNetCore.Components.Web;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// The editor's components rendered from descriptors (golden rule 2): node cards (R1.27), named inputs (R1.48), the
/// widget panel (R1.26) and the Designer and Expert views with Auto chips (R1.50).
/// </summary>
public sealed class EditorComponentTests : ClientTestContext
{
    private readonly EditorModel _model = new(TestWidgets.All);
    private readonly EditorSession _session;

    public EditorComponentTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _model.Load(EditorModelTests.HelloWorld());
        _session.SetResources(["Echo", "Local Ollama"], [new StoredFileDto(Guid.NewGuid(), "sample.md", 10, FakeNeuRailApi.Now)], WorkspaceNames.Of(["Tone"], ["OpenAIKey"], ["Docs"]));
    }

    [Fact]
    public async Task WorkflowCanvas_LinkReleasedFromAnOutputNothingTakes_SaysSo()
    {
        var model = new EditorModel([TestWidgets.TextInput]);
        var source = model.AddNode(TestWidgets.TextInput.TypeId, 0, 0);
        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(new EditorSession(model, Guid.NewGuid())));

        await cut.InvokeAsync(() => cut.Instance.LinkReleased(source.Id, "text", 0, 0, 0, 0));

        Assert.Equal("No widget takes this output yet.", cut.Find("#link-picker .picker-empty").TextContent);
        Assert.Empty(cut.FindAll("#link-picker-search"));
    }

    [Fact]
    public void NodeCard_RendersHeaderPortsAndBasicFields()
    {
        var cut = RenderCard("llm");

        var card = cut.Find("[data-node=llm]");
        Assert.Contains("left: 0px; top: 0px; --accent:", card.GetAttribute("style"), StringComparison.Ordinal);
        Assert.Equal("LLM Chat", cut.Find("button.label").TextContent);
        Assert.Equal(("prompt", "text"), (cut.Find("[data-port-in]").GetAttribute("data-port-in"), cut.Find("[data-port-in]").GetAttribute("data-type")));
        Assert.Equal("response", cut.Find("[data-port-out]").GetAttribute("data-port-out"));
        Assert.Equal(["Inputs", "Output"], cut.FindAll(".section-title").Select(title => title.TextContent));
        Assert.Equal(["Connection *", "Model *"], cut.FindAll(".field-label label").Select(label => label.TextContent));
        Assert.Empty(cut.FindAll(".badge"));
    }

    [Fact]
    public void NodeCard_WithProblems_ShowsTheBadgeWithThem()
    {
        var node = _model.AddNode("flowchemy.llm-chat", 0, 0);

        var cut = RenderCard(node.Id);

        var label = cut.Find(".issues-badge.error").GetAttribute("aria-label");
        Assert.StartsWith("Errors: ", label, StringComparison.Ordinal);
        Assert.Contains($"The input \"Prompt\" of widget \"{node.Id}\" isn't linked. Link an upstream widget to it. (FCH4006)", label, StringComparison.Ordinal);
    }

    [Fact]
    public void NodeCard_UnknownType_SaysSo()
    {
        _model.Load(new WorkflowDocument { Id = "main", Name = "Main", Widgets = [new WidgetNode { Id = "old", Type = "acme.gone", Version = 1, Position = new Position(0, 0) }] });

        var cut = RenderCard("old");

        Assert.Contains("Unknown widget type \"acme.gone\".", cut.Find(".section").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void NodeCard_DesignerView_ShowsAutoChipsThatExplain()
    {
        var cut = RenderCard("llm");

        Assert.Equal(["Auto System prompt", "Auto Temperature", "Auto Max output tokens"], cut.FindAll(".auto .chip").Select(chip => chip.TextContent.Trim()));
        cut.On(screen => screen.FindAll(".auto .chip")[1].Click());

        Assert.Equal("Temperature: 0.7. The widget's default. Switch to Expert view to change it.", cut.Find(".reveal").TextContent.Trim());
        Assert.Equal("true", cut.FindAll(".auto .chip")[1].GetAttribute("aria-expanded"));
    }

    [Fact]
    public void NodeCard_DesignerView_SetValueSaysWhere()
    {
        _model.SetProperty("llm", "temperature", JsonValue.Create(1.5));
        var cut = RenderCard("llm");

        cut.On(screen => screen.FindAll(".auto .chip")[1].Click());

        Assert.Equal("Temperature: 1.5. Set in Expert view.", cut.Find(".reveal").TextContent.Trim());
    }

    [Fact]
    public void NodeCard_ExpertView_ShowsAdditionalParametersOnRequest()
    {
        _session.View = EditorView.Expert;
        var cut = RenderCard("llm");
        Assert.Empty(cut.FindAll(".auto"));

        cut.On("button.additional", each => each.Click());

        Assert.Equal("true", cut.Find("button.additional").GetAttribute("aria-expanded"));
        Assert.Equal(["Connection *", "Model *", "System prompt", "Temperature", "Max output tokens"], cut.FindAll(".field-label label").Select(label => label.TextContent));
    }

    [Fact]
    public void NodeCard_Rename_SetsTheLabelOnEnter()
    {
        var cut = RenderCard("llm");

        cut.On("button.label", each => each.DoubleClick());
        cut.On("input.label-input", each => each.Input("Writer"));
        cut.On("input.label-input", each => each.KeyDown(new KeyboardEventArgs { Key = "Enter" }));

        Assert.Equal("Writer", _model.Find("llm")!.Label);
        Assert.Equal("Writer", cut.Find("button.label").TextContent);
    }

    [Fact]
    public void NodeCard_RenameToTheWidgetsName_ClearsTheLabel()
    {
        var cut = RenderCard("template");

        cut.On("button.label", each => each.KeyDown(new KeyboardEventArgs { Key = "F2" }));
        cut.On("input.label-input", each => each.Input("Prompt Template"));
        cut.On("input.label-input", each => each.Blur());

        Assert.Null(_model.Find("template")!.Label);
    }

    [Fact]
    public void NodeCard_RenameEscaped_KeepsTheLabel()
    {
        var cut = RenderCard("template");

        cut.On("button.label", each => each.KeyDown(new KeyboardEventArgs { Key = "Enter" }));
        cut.On("input.label-input", each => each.Input("Other"));
        cut.On("input.label-input", each => each.KeyDown(new KeyboardEventArgs { Key = "Escape" }));

        Assert.Equal("Greeting", _model.Find("template")!.Label);
        Assert.Empty(cut.FindAll("input.label-input"));
    }

    [Fact]
    public void NodeCard_ClickAndRemove_SelectAndRemoveTheWidget()
    {
        var cut = RenderCard("llm");

        cut.On("[data-node=llm]", each => each.Click());
        Assert.Equal("llm", _session.Selected);

        cut.On("button[aria-label='Remove LLM Chat']", each => each.Click());
        Assert.Null(_model.Find("llm"));
    }

    [Fact]
    public void NodeCard_Unchanged_DoesntRenderAgain()
    {
        var cut = RenderCard("llm");
        // A key/value field gets a new parameter object each time its card renders, so its render count shows the
        // card's renders.
        _session.View = EditorView.Expert;
        cut = RenderCard("template");
        cut.On("button.additional", each => each.Click());
        var field = cut.FindComponent<Client.Editor.Properties.KeyValuePropertyEditor>();
        var renders = field.RenderCount;

        cut.Render();
        _model.SetLabel("greeting", "Other card");
        cut.Render();
        Assert.Equal(renders, field.RenderCount);

        _model.SetLabel("template", "Writer");
        cut.Render();
        Assert.True(field.RenderCount > renders);
        Assert.Equal("Writer", cut.Find("button.label").TextContent);
    }

    [Fact]
    public void MultiInput_ShowsNamedInputsWithTheirSourcesAndHandles()
    {
        var cut = RenderCard("template");

        Assert.Equal(["greeting", "tone"], cut.FindAll(".entry [data-port-name]").Select(handle => handle.GetAttribute("data-port-name")));
        Assert.Equal(["← Text Input", "← Text Input"], cut.FindAll(".entry-source").Select(source => source.TextContent));
    }

    [Fact]
    public async Task MultiInput_AddInput_AddsANamedInput()
    {
        var cut = RenderCard("template");

        // Each event is awaited: under load the renderer can still be busy when a helper returns.
        await cut.Find("#template-input-add-input").ClickAsync(new MouseEventArgs());
        await cut.Find("#template-input-new-input").InputAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "audience" });
        await cut.Find("#template-input-new-input").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });

        Assert.Equal(["greeting", "tone", "audience"], _model.Find("template")!.NamesOf("input"));
        Assert.Contains("not linked", cut.FindAll(".entry")[2].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void MultiInput_BadName_ShowsWhyAndCancelKeepsNothing()
    {
        var cut = RenderCard("template");

        cut.On("#template-input-add-input", each => each.Click());
        cut.On("#template-input-new-input", each => each.Input("Tone"));
        cut.On("button[aria-label='Add the input']", each => each.Click());
        Assert.Contains("lowercase letter", cut.Find(".add-error").TextContent, StringComparison.Ordinal);

        cut.On("#template-input-new-input", each => each.KeyDown(new KeyboardEventArgs { Key = "Escape" }));
        Assert.Empty(cut.FindAll(".add-error"));
        Assert.Equal(2, _model.Find("template")!.NamesOf("input").Count);
    }

    [Fact]
    public void MultiInput_MoveUpAndDrop_Reorder()
    {
        var cut = RenderCard("template");

        cut.On("button[aria-label='Move tone up']", each => each.Click());
        Assert.Equal(["tone", "greeting"], _model.Find("template")!.NamesOf("input"));

        cut.On(screen => screen.FindAll(".entry")[1].DragStart());
        cut.On(screen => screen.FindAll(".entry")[0].DragEnter());
        cut.On(screen => screen.FindAll(".entry")[0].Drop());

        Assert.Equal(["greeting", "tone"], _model.Find("template")!.NamesOf("input"));
        Assert.Equal(["greeting", "tone", null], _model.Links.Select(link => link.Name));
    }

    [Fact]
    public void MultiInput_RemoveNamedAndUnnamed_RemovesThem()
    {
        _model.AddNode("flowchemy.text-input", 0, 0);
        _model.Connect(new PortAddress("text-input", "text"), new PortAddress("template", "input"));
        var cut = RenderCard("template");

        cut.On("button[aria-label='Remove the link from Text Input']", each => each.Click());
        cut.On("button[aria-label='Remove the input tone']", each => each.Click());

        Assert.Equal(["greeting"], _model.Find("template")!.NamesOf("input"));
        Assert.Equal(2, _model.Links.Count);
    }

    [Fact]
    public void MultiInput_SettingsAsAutoChipsOrChoices()
    {
        var cut = RenderCard("template");
        Assert.Equal(["Auto Combine", "Auto If a source fails", "Auto Variables"], cut.FindAll(".auto .chip").Select(chip => chip.TextContent.Trim()));
        cut.On(screen => screen.FindAll(".auto .chip")[0].Click());
        Assert.Contains("Linked values arrive as a list", cut.Find(".reveal").TextContent, StringComparison.Ordinal);

        _session.View = EditorView.Expert;
        cut = RenderCard("template");

        Assert.Equal(["Combine", "If a source fails"], cut.FindAll(".settings label").Select(label => label.TextContent));
    }

    [Fact]
    public void WidgetPanel_ListsCategoriesInOrderAndSearches()
    {
        // Expert view offers every widget; Designer view leaves out Document Loader (below).
        _session.View = EditorView.Expert;
        var cut = RenderPanel();

        Assert.Equal(["Gather", "Think", "Shape", "Testing"], cut.FindAll(".category-name").Select(header => header.TextContent));
        cut.On("#widget-search", each => each.Input("chat"));
        Assert.Equal(["LLM Chat"], cut.FindAll(".widget-name").Select(name => name.TextContent));
        cut.On("#widget-search", each => each.Input("shape"));
        Assert.Equal(["Text Output"], cut.FindAll(".widget-name").Select(name => name.TextContent));
        cut.On("#widget-search", each => each.Input("nothing like this"));
        Assert.Contains("No widget matches", cut.Find("#no-widgets").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void WidgetPanel_DesignerView_OffersDataSourceInsteadOfDocumentLoader()
    {
        var session = new EditorSession(new EditorModel([.. TestWidgets.All, TestWidgets.DataSource]), Guid.NewGuid());
        var cut = Render<WidgetPanel>(parameters => parameters.AddCascadingValue(session));

        cut.OpenGroups();
        var designer = cut.FindAll(".widget-name").Select(name => name.TextContent).ToList();
        cut.On("#view-expert", each => each.Click());
        cut.OpenGroups();
        var expert = cut.FindAll(".widget-name").Select(name => name.TextContent).ToList();

        Assert.Contains("Data Source", designer);
        Assert.DoesNotContain("Document Loader", designer);
        Assert.Contains("Document Loader", expert);
        Assert.Contains("Data Source", expert);
    }

    [Fact]
    public void WidgetPanel_Search_ShowsOneRankedListAndClearsBackToCategories()
    {
        // R4.19: "text" starts two names (Text Input, Text Output); they come before widgets that only describe text.
        _session.View = EditorView.Expert;
        var cut = RenderPanel();

        cut.On("#widget-search", each => each.Input("text"));

        Assert.Equal([WidgetPanel.ResultsHeading], cut.FindAll(".category-name").Select(header => header.TextContent));
        Assert.Equal(["Text Input", "Text Output"], cut.FindAll(".widget-name").Select(name => name.TextContent).Take(2));
        cut.On("#widget-search", each => each.Input(string.Empty));
        Assert.Equal("Gather", cut.FindAll(".category-name")[0].TextContent);
    }

    [Fact]
    public void WidgetPanel_Categories_FollowTheDescriptorsOrderThenTheName()
    {
        // R4.20: the order comes from the widgets' metadata; Gather leads, and categories Core doesn't list go by name.
        NeuRail.Core.Descriptors.WidgetDescriptor In(string category, int order) =>
            TestWidgets.TextInput with { TypeId = "test." + category, Name = category + " widget", Category = category, CategoryOrder = order };
        var session = new EditorSession(new EditorModel([In("Zebra", 4), In("Shape", 2), In("Acme", 4), In("Gather", 0)]), Guid.NewGuid());

        var cut = Render<WidgetPanel>(parameters => parameters.AddCascadingValue(session));

        Assert.Equal(["Gather", "Shape", "Acme", "Zebra"], cut.FindAll(".category-name").Select(header => header.TextContent));
    }

    [Fact]
    public void WidgetPanel_DesignerView_LeavesOutAnyWidgetForExperts()
    {
        // R4.20: the audience is the widget's own metadata, not a list in the panel.
        var expertOnly = TestWidgets.TextInput with { TypeId = "acme.raw", Name = "Raw Reader", Audience = NeuRail.Core.Widgets.WidgetAudience.Expert };
        var session = new EditorSession(new EditorModel([TestWidgets.TextInput, expertOnly]), Guid.NewGuid());

        var cut = Render<WidgetPanel>(parameters => parameters.AddCascadingValue(session));
        cut.OpenGroups();
        var designer = cut.FindAll(".widget-name").Select(name => name.TextContent).ToList();
        cut.On("#view-expert", each => each.Click());

        Assert.Equal(["Text Input"], designer);
        Assert.Equal(["Raw Reader", "Text Input"], cut.FindAll(".widget-name").Select(name => name.TextContent));
    }

    [Fact]
    public void WorkflowCanvas_LoopFromAFile_MarksItsCardsAndLinksUntilFixed()
    {
        // R4.16: llm → template closes a loop with template → llm; greeting and tone only feed it.
        var workflow = EditorModelTests.HelloWorld();
        var model = new EditorModel([.. TestWidgets.All, Looping]);
        model.Load(workflow with
        {
            Widgets = [.. workflow.Widgets, new WidgetNode { Id = "back", Type = Looping.TypeId, Version = 1, Position = new Position(0, 0) }],
            Links = [.. workflow.Links, new Link("llm.response", "back.input"), new Link("back.prompt", "template.input")],
        });
        var session = new EditorSession(model, Guid.NewGuid());

        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(session));

        Assert.Equal(["template", "llm", "back"], cut.FindAll(".card.in-loop").Select(card => card.GetAttribute("data-node")));
        Assert.Equal(3, cut.FindAll("g.link.in-loop").Count);
        Assert.Contains("(FCH4005)", cut.Find("[data-node=back] .issues-badge").GetAttribute("aria-label"), StringComparison.Ordinal);

        cut.On(_ => model.RemoveNode("back"));

        Assert.Empty(cut.FindAll(".card.in-loop"));
        Assert.Empty(cut.FindAll("g.link.in-loop"));
        Assert.DoesNotContain(session.IssuesOf(model.Find("llm")!), item => item.Code == NeuRail.Core.Validation.IssueCodes.Cycle);
    }

    [Fact]
    public async Task WorkflowCanvas_LinkRefusedForALoop_LightsTheRouteUntilTheNextChange()
    {
        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(_session));

        await cut.InvokeAsync(() => cut.Instance.LinkDropped("llm", "response", "template", "input", null));

        Assert.Equal(["template", "llm"], cut.FindAll(".card.loop-route").Select(card => card.GetAttribute("data-node")));
        Assert.Equal("template.prompt>llm.prompt", cut.Find("g.link.loop-route").GetAttribute("data-link"));

        await cut.InvokeAsync(() => _model.MoveNode("greeting", 48, 48));

        Assert.Empty(cut.FindAll(".loop-route"));
    }

    [Fact]
    public async Task WorkflowCanvas_LinkRefusedForALoop_BackgroundClickPutsTheLightOut()
    {
        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(_session));
        await cut.InvokeAsync(() => cut.Instance.LinkDropped("llm", "response", "template", "input", null));

        await cut.InvokeAsync(() => cut.Instance.BackgroundClicked());

        Assert.Empty(cut.FindAll(".loop-route"));
    }

    [Fact]
    public async Task WorkflowCanvas_LinkRefusedForAnotherReason_LightsNothing()
    {
        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(_session));

        await cut.InvokeAsync(() => cut.Instance.LinkDropped("llm", "response", "llm", "prompt", null));

        Assert.Empty(cut.FindAll(".loop-route"));
    }

    [Fact]
    public async Task WorkflowCanvas_LinkPicker_RanksLikeThePanelsSearch()
    {
        // R4.19: the picker for a dropped link searches and ranks the way the panel does.
        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(_session));
        await cut.InvokeAsync(() => cut.Instance.LinkReleased("greeting", "text", 0, 0, 0, 0));

        // Each word must match somewhere: "template" in the name, "widget" in the description.
        cut.On("#link-picker-search", each => each.Input("template widget"));

        Assert.Equal(["flowchemy.prompt-template"], cut.FindAll("#link-picker .picker-item").Select(item => item.GetAttribute("data-widget")));
    }

    [Fact]
    public void NodeCard_SavedByANewerVersion_WarnsOnTheCard()
    {
        // R4.17: a widget saved by a newer version than the server's shows a warning on its card, without a Check.
        var workflow = EditorModelTests.HelloWorld();
        _model.Load(workflow with { Widgets = [.. workflow.Widgets.Select(widget => widget.Id == "llm" ? widget with { Version = 4 } : widget)] });

        var cut = RenderCard("llm");

        var badge = cut.Find(".issues-badge").GetAttribute("aria-label")!;
        Assert.Contains("Widget \"llm\" was saved by version 4 of LLM Chat; this server has version 1.", badge, StringComparison.Ordinal);
        Assert.Contains("(FCH3012)", badge, StringComparison.Ordinal);
        Assert.Equal(4, _model.ToDocument().Widgets.Single(widget => widget.Id == "llm").Version);
    }

    [Fact]
    public void NodeCard_UpgradedOnOpening_SaysWhatChangedUntilForgotten()
    {
        // R4.17: the upgrade note of the workflow just opened shows on the widget's card.
        _session.SetUpgrades([NeuRail.Core.Validation.ValidationIssue.Info(NeuRail.Core.Validation.IssueCodes.WidgetMigrated, "Widget \"llm\" was version 1 and is now version 2. Its Store moved.", "None needed; save or export to keep the new version.").On("llm")]);

        var cut = RenderCard("llm");

        Assert.Contains("Its Store moved.", cut.Find(".issues-badge").GetAttribute("aria-label"), StringComparison.Ordinal);
        Assert.Contains(_session.OpenIssues(), item => item.Code == NeuRail.Core.Validation.IssueCodes.WidgetMigrated);

        _session.SetUpgrades([]);

        Assert.DoesNotContain(_session.OpenIssues(), item => item.Code == NeuRail.Core.Validation.IssueCodes.WidgetMigrated);
        Assert.Throws<ArgumentNullException>(() => _session.SetUpgrades(null!));
    }

    private static NeuRail.Core.Descriptors.WidgetDescriptor Looping { get; } = TestWidgets.PromptTemplate with { TypeId = "test.looping", Name = "Looping" };

    [Fact]
    public void WidgetPanel_AProjectLoads_EveryGroupIsCollapsedUntilOpened()
    {
        var cut = RenderPanel();

        Assert.All(cut.FindAll(".category-header"), header => Assert.Equal("false", header.GetAttribute("aria-expanded")));
        Assert.Empty(cut.FindAll(".widget-name"));
        Assert.Equal("Bring in what you know", cut.FindAll(".category-hint")[0].TextContent);
        cut.On(screen => screen.FindAll(".category-header")[0].Click());

        Assert.Equal("true", cut.FindAll(".category-header")[0].GetAttribute("aria-expanded"));
        Assert.Contains("Text Input", cut.FindAll(".widget-name").Select(name => name.TextContent));

        // The panel closes after a widget is added; opened again, it still shows the group.
        Assert.Contains("Text Input", RenderPanel().FindAll(".widget-name").Select(name => name.TextContent));
        cut.On(screen => screen.FindAll(".category-header")[0].Click());
        Assert.Empty(cut.FindAll(".widget-name"));
    }

    [Fact]
    public void WidgetPanel_Search_ShowsMatchesOfCollapsedGroups()
    {
        var cut = RenderPanel();

        cut.On("#widget-search", each => each.Input("chat"));

        Assert.Equal(["LLM Chat"], cut.FindAll(".widget-name").Select(name => name.TextContent));
    }

    [Fact]
    public void WidgetPanel_ClickAndDrag_AddAndRememberTheType()
    {
        string? added = null;
        var cut = RenderPanel(onAdd: type => added = type);

        cut.OnWidget("flowchemy.llm-chat", each => each.Click());
        cut.OnWidget("flowchemy.text-output", each => each.DragStart());

        Assert.Equal("flowchemy.llm-chat", added);
        Assert.Equal("flowchemy.text-output", _session.DraggedWidget);
    }

    [Fact]
    public void WidgetPanel_PinAndView_ReportTheChoices()
    {
        WidgetPanelMode? mode = null;
        EditorView? view = null;
        var closed = false;
        var cut = RenderPanel(onMode: chosen => mode = chosen, onView: chosen => view = chosen, onClose: () => closed = true);
        Assert.Contains("floating", cut.Find("#widget-panel").ClassName, StringComparison.Ordinal);

        cut.On("#pin-panel", each => each.Click());
        cut.On("#view-expert", each => each.Click());
        cut.On("#close-panel", each => each.Click());

        Assert.Equal((WidgetPanelMode.Docked, EditorView.Expert, true), (mode, view, closed));
        Assert.Equal(EditorView.Expert, _session.View);
        Assert.Equal("true", cut.Find("#view-expert").GetAttribute("aria-checked"));
    }

    [Fact]
    public void WidgetPanel_Docked_OffersToFloat()
    {
        WidgetPanelMode? mode = null;
        var cut = RenderPanel(WidgetPanelMode.Docked, onMode: chosen => mode = chosen);

        Assert.Equal("Unpin the panel so it floats", cut.Find("#pin-panel").GetAttribute("aria-label"));
        cut.On("#pin-panel", each => each.Click());

        Assert.Equal(WidgetPanelMode.Floating, mode);
    }

    private IRenderedComponent<NodeCard> RenderCard(string id) => Render<NodeCard>(parameters => parameters
        .Add(card => card.Node, _model.Find(id)!)
        .AddCascadingValue(_session));

    private IRenderedComponent<WidgetPanel> RenderPanel(
        WidgetPanelMode panelMode = WidgetPanelMode.Floating,
        Action<string>? onAdd = null,
        Action<WidgetPanelMode>? onMode = null,
        Action<EditorView>? onView = null,
        Action? onClose = null) => Render<WidgetPanel>(parameters => parameters
        .Add(panel => panel.Mode, panelMode)
        .Add(panel => panel.OnAdd, onAdd ?? (_ => { }))
        .Add(panel => panel.ModeChanged, onMode ?? (_ => { }))
        .Add(panel => panel.ViewChanged, onView ?? (_ => { }))
        .Add(panel => panel.OnClose, onClose ?? (() => { }))
        .AddCascadingValue(_session));
}
