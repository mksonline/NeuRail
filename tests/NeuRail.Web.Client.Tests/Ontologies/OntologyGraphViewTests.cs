using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>
/// The graph as Blazor renders it (M18.2): what the canvas module is given, and what its callbacks do. The module itself is
/// faked, as for the workflow canvas; its geometry is checked by hand.
/// </summary>
public sealed partial class OntologyGraphViewTests : ClientTestContext
{
    private readonly BunitJSModuleInterop _module;
    private readonly BunitJSModuleInterop _canvas;
    private readonly OntologyPicture _picture = new();
    private readonly OntologyEditorModel _model = new();
    private OntologySelection _selection = OntologySelection.Whole;
    private OntologyLayout? _layout;
    private OntologySelection? _drawn;
    private OntologySampleReport? _report;
    private readonly List<GraphAnswer> _answers = [];
    private int _addSource;

    public OntologyGraphViewTests()
    {
        _module = JSInterop.SetupModule(WorkflowCanvas.ModulePath);
        _module.Mode = JSRuntimeMode.Loose;
        _canvas = _module.SetupModule(call => call.Identifier == "attachGraph");
        _canvas.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Render_Hr_CirclesChipsAndBoxWithTheirAttributes()
    {
        var cut = Show(OntologySamples.HrYaml);

        Assert.Equal(["Employee", "Designation"], cut.FindAll("[data-node]").Select(node => node.GetAttribute("data-node")));
        var employee = cut.Find("[data-node='Employee']");
        Assert.Equal("60", employee.GetAttribute("data-r"));
        Assert.StartsWith("Employee, confirmed thing, 4 details, 2 links", employee.GetAttribute("aria-label"), StringComparison.Ordinal);
        Assert.NotEmpty(employee.QuerySelectorAll(".lock"));
        Assert.Equal("""["Employee","Designation"]""", cut.Find("[data-box='hr-db']").GetAttribute("data-members"));
        Assert.Equal(2, cut.FindAll("g[data-link]").Count);
        var loop = cut.FindAll("g[data-link]").Single(link => link.GetAttribute("data-from") == link.GetAttribute("data-to"));
        var chip = cut.FindAll("[data-chip]").Single(each => each.GetAttribute("data-chip") == loop.GetAttribute("data-link")).QuerySelector(".chip")!;
        Assert.Contains("reports to", chip.TextContent, StringComparison.Ordinal);
        Assert.Contains("Manager", chip.TextContent, StringComparison.Ordinal);
        Assert.Equal("Each Employee reports to one Employee, the Manager.", chip.GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll("#graph-guess"));
        _canvas.VerifyInvoke("refresh");
    }

    [Fact]
    public void Render_EmptyOntology_ShowsTheEmptyState()
    {
        var cut = Show("name: Empty\n");

        Assert.Contains("Nothing here yet", cut.Find("#graph-empty").TextContent, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-node]"));
    }

    [Fact]
    public void Render_TextThatDoesntRead_SaysToFixTheText()
    {
        var cut = Show("classes: [");

        Assert.Contains("Fix the text to see the graph", cut.Find("#graph-unreadable").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_BreaksLater_KeepsTheLastPictureAndSaysSo()
    {
        var cut = Show(OntologySamples.HrYaml);

        _model.Edit("classes: [");
        _picture.Update(_model);
        cut.Render();

        Assert.Equal(2, cut.FindAll("[data-node]").Count);
        Assert.Contains("Fix the text", cut.Find("#graph-stale").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Click_CircleArrowAndBackground_ChangeTheSelection()
    {
        var cut = Show(OntologySamples.HrYaml);
        var loop = cut.FindAll("g[data-link]").Single(link => link.GetAttribute("data-from") == link.GetAttribute("data-to")).GetAttribute("data-link")!;

        await cut.InvokeAsync(() => cut.Instance.NodeClicked("Designation"));
        Assert.Equal(OntologySelection.OfThing("Designation"), _selection);
        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find("[data-node='Designation']").GetAttribute("aria-pressed")));

        await cut.InvokeAsync(() => cut.Instance.LinkClicked(loop));
        Assert.Equal(OntologySelection.OfLink("Employee", "manager"), _selection);
        cut.WaitForAssertion(() => Assert.Contains("selected", cut.Find($"g[data-link='{loop}']").ClassList));

        await cut.InvokeAsync(() => cut.Instance.BackgroundClicked());
        Assert.Equal(OntologySelection.Whole, _selection);
    }

    [Fact]
    public async Task Keyboard_ArrowsMoveFocusEnterSelects()
    {
        var cut = Show(OntologySamples.HrYaml);

        await cut.InvokeAsync(() => cut.Instance.ArrowPressed("Employee", "ArrowRight"));

        Assert.Equal("Designation", _canvas.VerifyInvoke("focusNode").Arguments[0]);
        Assert.Equal("0", cut.Find("[data-node='Designation']").GetAttribute("tabindex"));
        Assert.Equal("-1", cut.Find("[data-node='Employee']").GetAttribute("tabindex"));

        // Enter on a focused button is its click.
        cut.On("[data-node='Designation']", each => each.Click());
        Assert.Equal(OntologySelection.OfThing("Designation"), _selection);
    }

    [Fact]
    public async Task Keyboard_NothingThatWayOrAnotherKey_KeepsTheFocus()
    {
        var cut = Show(OntologySamples.HrYaml);

        await cut.InvokeAsync(() => cut.Instance.ArrowPressed("Designation", "ArrowRight"));
        await cut.InvokeAsync(() => cut.Instance.ArrowPressed("Designation", "Home"));

        _canvas.VerifyNotInvoke("focusNode");
    }

    [Fact]
    public void Search_EnterGlidesAndSelects()
    {
        var cut = Show(OntologySamples.HrYaml);

        cut.On("#graph-find", each => each.Input("boss"));
        cut.WaitForAssertion(() => Assert.Contains("boss", cut.Find("#graph-hits").TextContent, StringComparison.Ordinal));
        cut.On("#graph-find", each => each.KeyDown("Enter"));

        cut.WaitForAssertion(() => Assert.Equal(OntologySelection.OfLink("Employee", "manager"), _selection));
        cut.WaitForAssertion(() => _canvas.VerifyInvoke("flyTo"));
        Assert.Empty(cut.FindAll("#graph-hits"));
    }

    [Fact]
    public void Search_NothingFound_SaysWhereItLooks()
    {
        var cut = Show(OntologySamples.HrYaml);

        cut.On("#graph-find", each => each.Input("zebra"));

        cut.WaitForAssertion(() => Assert.Contains("Nothing starts with that", cut.Find("#graph-no-hits").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void Drafts_AreDashedAndSayDraftInTheirLabel()
    {
        var cut = Show(OntologySamples.HrYaml.Replace("neurail.values_of: Designation, neurail.status: confirmed", "neurail.values_of: Designation, neurail.status: draft", StringComparison.Ordinal));

        var designation = cut.Find("[data-node='Designation']");
        Assert.Contains("draft", designation.ClassList);
        Assert.StartsWith("Designation, draft thing", designation.GetAttribute("aria-label"), StringComparison.Ordinal);
        Assert.Contains("confirmed", cut.Find("[data-node='Employee']").ClassList);
        Assert.Contains(cut.FindAll("[data-chip] .chip"), chip => chip.ClassList.Contains("draft") && chip.GetAttribute("aria-label")!.EndsWith("A draft.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Move_ReportsTheNewLayout()
    {
        var cut = Show(OntologySamples.HrYaml);
        var before = _picture.Layout.Things["Designation"];

        await cut.InvokeAsync(() => cut.Instance.NodeMoved("Designation", 480, 312));

        Assert.Equal(before with { X = 480, Y = 312 }, _layout!.Things["Designation"]);

        await cut.InvokeAsync(() => cut.Instance.BoxMoved("hr-db", 24, -48));

        Assert.Equal((504d, 264d), (_layout!.Things["Designation"].X, _layout.Things["Designation"].Y));
    }

    [Fact]
    public async Task Move_ToWhereItIsOrOfAThingThatIsGone_ReportsNothing()
    {
        var cut = Show(OntologySamples.HrYaml);
        var place = _picture.Layout.Things["Employee"];

        await cut.InvokeAsync(() => cut.Instance.NodeMoved("Employee", place.X, place.Y));
        await cut.InvokeAsync(() => cut.Instance.NodeMoved("Gone", 24, 24));

        Assert.Null(_layout);
    }

    [Fact]
    public void Legend_ListsTheThreeStates()
    {
        var cut = Show(OntologySamples.HrYaml);
        Assert.Empty(cut.FindAll("#graph-legend"));

        cut.On("#graph-help", each => each.Click());

        Assert.Equal(3, cut.FindAll("#graph-legend li").Count);
        Assert.Equal("true", cut.Find("#graph-help").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void FirstOpen_AllDraftsAndNothingChecked_ShowsTheGuessCard()
    {
        var drafts = OntologySamples.HrYaml.Replace("status: confirmed", "status: draft", StringComparison.Ordinal).Replace(", neurail.match: \"1\"", string.Empty, StringComparison.Ordinal);
        var cut = Show(drafts);
        Assert.Contains("only counts come back", cut.Find("#graph-guess").TextContent, StringComparison.Ordinal);

        cut.On("#graph-guess-close", each => each.Click());

        Assert.Empty(cut.FindAll("#graph-guess"));
    }

    [Fact]
    public void Names_WithMarkupAndQuotes_StayText()
    {
        var cut = Show("""
            name: Odd
            classes:
              "<b>A \"1\" & 'x'</b>":
                slots: [id]
            slots:
              id: { identifier: true }
            """);

        var node = Assert.Single(cut.FindAll("[data-node]"));
        Assert.Equal("<b>A \"1\" & 'x'</b>", node.GetAttribute("data-node"));
        Assert.Empty(node.QuerySelectorAll("b"));
    }

    [Fact]
    public async Task Viewport_Zoomed_ShowsThePercent()
    {
        var cut = Show(OntologySamples.HrYaml);

        await cut.InvokeAsync(() => cut.Instance.ViewportChanged(0, 0, 0.5));

        cut.WaitForAssertion(() => Assert.Equal("50%", cut.Find("#graph-zoom").TextContent));
    }

    [Fact]
    public async Task Dispose_DetachesTheModule()
    {
        Show(OntologySamples.HrYaml);

        await DisposeComponentsAsync();

        _canvas.VerifyInvoke("dispose");
    }

    private IRenderedComponent<OntologyGraphView> Show(string text, string? question = null, string? suggested = null, string? focused = null)
    {
        _model.Load(new OntologyDto(Guid.NewGuid(), "Test", null, OntologyFormat.Yaml, text, suggested, null, FakeNeuRailApi.Now, FakeNeuRailApi.Now, null, 1));
        _picture.Update(_model, _report);
        IRenderedComponent<OntologyGraphView>? cut = null;
        cut = Render<OntologyGraphView>(parameters => parameters
            .Add(view => view.Model, _model)
            .Add(view => view.Picture, _picture)
            .Add(view => view.Preview, question is null ? null : QuestionPreview.Of(_model.Document!, question))
            .Add(view => view.Focused, focused)
            .Add(view => view.FocusedChanged, thing => cut!.Render(again => again.Add(view => view.Focused, thing)))
            .Add(view => view.Answered, _answers.Add)
            .Add(view => view.QuestionEnded, () => cut!.Render(again => again.Add(view => view.Preview, null)))
            .Add(view => view.LinkAdded, link => _drawn = link)
            .Add(view => view.AddSource, () => _addSource++)
            .Add(view => view.Changed, chosen =>
            {
                _picture.Update(_model, _report);
                _layout = _model.Layout;
                _selection = chosen ?? cut!.Instance.Selection;
                cut!.Render(again => again.Add(view => view.Selection, _selection));
            })
            .Add(view => view.SelectionChanged, selection =>
            {
                _selection = selection;
                cut!.Render(again => again.Add(view => view.Selection, selection));
            }));
        return cut;
    }
}
