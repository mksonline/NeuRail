using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.TestKit.Ontology;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <content>What the graph does beyond editing (M18.4): a tried question, suggestions, the focus on one thing, collapsed boxes, the small map and what moves.</content>
public sealed partial class OntologyGraphViewTests
{
    // Both things are drafts; the links between them are confirmed.
    private static string DraftHr { get; } = OntologySamples.HrYaml
        .Replace("neurail.table: Employees, neurail.status: confirmed", "neurail.table: Employees, neurail.status: draft", StringComparison.Ordinal)
        .Replace("neurail.values_of: Designation, neurail.status: confirmed", "neurail.values_of: Designation, neurail.status: draft", StringComparison.Ordinal);

    [Fact]
    public async Task Ask_LightsThePacksThingsAndQuietsTheRest_AndEscapeEndsIt()
    {
        var cut = Show(OntologySamples.HrYaml, "who reports to Priya Shah?");

        Assert.DoesNotContain("quiet", cut.Find("[data-node='Employee']").ClassList);
        Assert.Contains("quiet", cut.Find("[data-node='Designation']").ClassList);
        var flowing = Assert.Single(cut.FindAll("g[data-link]"), link => link.QuerySelector(".flow") is not null);
        Assert.Equal(("Employee", "Employee"), (flowing.GetAttribute("data-from"), flowing.GetAttribute("data-to")));
        Assert.Single(cut.FindAll("g.quiet"));

        await cut.InvokeAsync(cut.Instance.EscapePressed);

        Assert.Empty(cut.FindAll(".quiet, .flow"));
    }

    [Fact]
    public async Task Focus_ShowsNeighboursAndEscapeEndsIt()
    {
        var cut = Show(BigOntology.Yaml(12, 14));
        var thing = cut.FindAll("[data-node]")[0].GetAttribute("data-node")!;

        cut.On(screen => screen.FindAll("[data-node]")[0].KeyDown("f"));

        cut.WaitForAssertion(() => Assert.Contains(thing, cut.Find("#graph-focused").TextContent, StringComparison.Ordinal));
        var graph = _picture.Graph!;
        var near = graph.Edges.Where(edge => edge.Thing == thing || edge.Target == thing).SelectMany(edge => new[] { edge.Thing, edge.Target }).Append(thing).ToHashSet();
        Assert.Equal(graph.Nodes.Select(each => each.Thing).Where(each => !near.Contains(each)), cut.FindAll(".node.quiet").Select(each => each.GetAttribute("data-node")));
        Assert.Equal(near.Count, 12 - cut.FindAll(".node.quiet").Count);

        await cut.InvokeAsync(cut.Instance.EscapePressed);

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#graph-focused, .quiet")));
    }

    [Fact]
    public async Task Frame_AsksForTheThingWithItsNeighboursOrTheirTiles()
    {
        var cut = Show(OntologySamples.HrYaml);

        await cut.InvokeAsync(() => cut.Instance.FrameAsync("Employee"));

        Assert.Equal(["Employee", "Designation"], Assert.IsType<string[]>(_canvas.VerifyInvoke("frame").Arguments[0]));
    }

    [Fact]
    public void Suggestions_AreDrawnAndAnsweredInPlace()
    {
        _report = new OntologySampleReport([], [])
        {
            Suggestions =
            [
                new(OntologySuggestionKind.Identifier, "Employee", "EmpID", null, 60, 60, 0),
                new(OntologySuggestionKind.ThingFromColumn, "Employee", "Designation", null, 60, 6, 0),
            ],
        };
        var cut = Show(OntologySamples.FreshHr);

        Assert.Equal(["ID? EmpID"], cut.FindAll(".proposal .chip").Select(chip => chip.TextContent));
        Assert.Equal("Designation?", cut.Find(".node.suggested").TextContent.Trim());
        cut.On("[aria-label^='Accept: Designation has 6 values']", each => each.Click());
        cut.On("[aria-label^='Dismiss: EmpID is different']", each => each.Click());

        // Its circle may be out of sight, so the canvas is asked to show it; a graph that opens with suggestions was fitted already.
        _canvas.VerifyNotInvoke("showGuesses");
        Assert.Equal([new GraphAnswer("thing:Employee.Designation", true), new GraphAnswer("id:Employee.EmpID", false)], _answers);
    }

    [Fact]
    public async Task DropADetail_MakesAThingAtThatPlace()
    {
        _canvas.Setup<CanvasPoint?>("toWorld", _ => true).SetResult(new CanvasPoint(603, 391));
        var cut = Show(OntologySamples.FreshHr);
        cut.On(".graph-canvas", each => each.Drop());
        Assert.Single(_model.Document!.Classes);

        cut.Render(again => again.Add(view => view.Dragged, new DraggedDetail("Employee", "LastName")).Add(view => view.DraggedChanged, dragged => cut.Render(more => more.Add(view => view.Dragged, dragged))));
        await cut.Find(".graph-canvas").DropAsync(new() { ClientX = 700, ClientY = 500 });

        cut.WaitForAssertion(() => Assert.Contains("LastName", _model.Document!.Classes.Keys));
        Assert.Equal((600, 384), (_model.Layout.Things["LastName"].X, _model.Layout.Things["LastName"].Y));
        Assert.Equal(OntologySelection.OfThing("LastName"), _selection);
        Assert.Contains("just-arrived", cut.Find("[data-node='LastName']").ClassList);
        Assert.Contains("--from-x:", cut.Find("[data-node='LastName']").GetAttribute("style"), StringComparison.Ordinal);
        // The drag is over, though the row it began on is gone and can't say so.
        Assert.DoesNotContain("taking", cut.Find(".graph-canvas").ClassList);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(13, false)]
    public void Drafts_MoreThanTwelve_DoNotPulse(int things, bool lively)
    {
        var yaml = "name: x\nclasses:\n" + string.Concat(Enumerable.Range(0, things).Select(i => $"  T{i}: {{ annotations: {{ neurail.status: draft }} }}\n"));

        var cut = Show(yaml);

        Assert.Equal(lively, cut.Find(".graph-canvas").ClassList.Contains("lively"));
    }

    [Fact]
    public async Task Confirm_LastDraft_ShowsTheRingsMoment()
    {
        var cut = Show(DraftHr);
        Assert.Empty(cut.FindAll("#graph-everything"));

        await cut.Find("[aria-label='Confirm Employee']").ClickAsync(new());
        Assert.Empty(cut.FindAll("#graph-everything"));
        await cut.Find("[aria-label='Confirm Designation']").ClickAsync(new());

        cut.WaitForAssertion(() => Assert.Contains("Chat understands everything on this map.", cut.Find("#graph-everything").TextContent, StringComparison.Ordinal));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#graph-everything")), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Confirm_LastThingWithADraftLink_WaitsForTheLink()
    {
        var cut = Show("""
            name: x
            classes:
              Order: { slots: [no, shop], annotations: { neurail.source: db, neurail.table: orders, neurail.status: draft } }
              Shop: { slots: [code], annotations: { neurail.source: db, neurail.table: shops } }
            slots:
              no: { identifier: true }
              code: { identifier: true }
              shop: { range: Shop, annotations: { neurail.status: draft } }
            """);

        await cut.Find("[aria-label='Confirm Order']").ClickAsync(new());
        Assert.True(_model.Document!.IsConfirmed("Order"));
        Assert.Empty(cut.FindAll("#graph-everything"));

        _model.Apply(document => OntologyMapEdits.ConfirmLink(document, "Order", "shop", null), "Confirm");
        _picture.Update(_model, _report);
        cut.Render(_ => { });
        Assert.NotNull(cut.Find("#graph-everything"));
    }

    [Fact]
    public void MiniMap_ShowsAboveFortyThings()
    {
        Assert.Empty(Show(BigOntology.Yaml(40, 10)).FindAll("#graph-mini"));
        var cut = Show(BigOntology.Yaml(41, 10));

        cut.On("#graph-mini svg", each => each.Click(new() { OffsetX = 100, OffsetY = 65 }));

        var middle = _canvas.VerifyInvoke("flyToPoint").Arguments;
        var places = _picture.Graph!.Nodes.Select(node => node.X).ToList();
        Assert.Equal((places.Min() + places.Max()) / 2, Assert.IsType<double>(middle[0]), 0.01);
    }

    [Fact]
    public async Task LargeMap_NobodyArranged_OpensWithItsLargeBoxesClosed()
    {
        var cut = Show(BigOntology.Yaml(150, 300));

        var tiles = cut.FindAll("[data-tile]");
        Assert.Equal(5, tiles.Count);
        Assert.Equal(150 - _picture.Graph!.Inside.Count, cut.FindAll(".node").Count);
        Assert.NotEmpty(cut.FindAll(".gathered"));

        await cut.InvokeAsync(() => cut.Instance.NodeDoubleClicked(tiles[0].GetAttribute("data-node")!));

        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll("[data-tile]").Count));
        cut.WaitForAssertion(() => _canvas.VerifyInvoke("showBox"));
        var hidden = _picture.Graph!.Inside.Keys.First();
        await cut.InvokeAsync(() => cut.Instance.FlyToAsync(OntologySelection.OfThing(hidden)));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find($"[data-node='{hidden}']")));
        _canvas.VerifyInvoke("flyTo");
    }

    [Fact]
    public async Task Box_CollapsedAndMovedAsATile_TakesItsThingsAlong()
    {
        var cut = Show(OntologySamples.HrYaml);
        var before = _model.Layout.Things["Employee"];

        await cut.Find("[aria-label='Collapse hr-db']").ClickAsync(new());
        var tile = _picture.Graph!.Tiles.Single();
        await cut.InvokeAsync(() => cut.Instance.NodeMoved(tile.Key, tile.X + 48, tile.Y - 24));

        Assert.Equal((before.X + 48, before.Y - 24), (_model.Layout.Things["Employee"].X, _model.Layout.Things["Employee"].Y));
        Assert.Contains("hr-db", OntologyLayoutRoundTrip().Collapsed);
        Assert.Empty(cut.FindAll(".node"));
    }

    [Fact]
    public void ReducedMotion_StylesheetTurnsEveryAnimationOff()
    {
        var css = File.ReadAllText(Path.Join(NeuRail.TestKit.RepositoryFiles.Root, "src", "NeuRail.Web.Client", "Ontologies", "OntologyGraphView.razor.css"));

        var still = css[css.LastIndexOf("@media (prefers-reduced-motion: reduce)", StringComparison.Ordinal)..];
        Assert.Contains(".graph-view *,", still, StringComparison.Ordinal);
        Assert.Contains("animation: none !important", still, StringComparison.Ordinal);
        Assert.Contains("transition: none !important", still, StringComparison.Ordinal);
        // What loops does so only where motion is welcome.
        var welcome = css[css.IndexOf("@media (prefers-reduced-motion: no-preference)", StringComparison.Ordinal)..css.IndexOf("@keyframes graph-appear", StringComparison.Ordinal)];
        Assert.Equal(System.Text.RegularExpressions.Regex.Count(css, "infinite"), System.Text.RegularExpressions.Regex.Count(welcome, "infinite"));
    }

    private NeuRail.Web.Client.Api.OntologyLayout OntologyLayoutRoundTrip() => NeuRail.Web.Client.Api.OntologyLayout.Read(_model.Layout.Write());
}
