using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>An ontology as a picture (M18.2): circles, arrows, boxes, and whose problem is whose.</summary>
public sealed class OntologyGraphTests
{
    private static OntologyGraph Build(OntologyDocument document, OntologyDocument? suggested = null, params string[] problemPaths) =>
        OntologyGraph.Build(document, suggested, GraphLayout.Arrange(document, OntologyLayout.Empty),
            [.. problemPaths.Select(path => new OntologyProblem(ValidationIssue.Warning("FCH7000", "A problem.", null).AtPath(path), null))]);

    private static OntologyDocument Read(string yaml) => OntologySerializer.Read(yaml).Document!;

    [Fact]
    public void Build_Hr_TwoNodesTwoEdgesOneBox()
    {
        var graph = Build(OntologySamples.Hr);

        Assert.Equal([("Employee", "4 details", true), ("Designation", "values of Designation", false)], graph.Nodes.Select(node => (node.Thing, node.Line, node.Locked)));
        Assert.Equal("Employee, confirmed thing, 4 details, 2 links, holds confidential details", graph.Nodes[0].Label);
        Assert.Equal([("designation", "has"), ("manager", "reports to")], graph.Edges.Select(edge => (edge.Link, edge.Wording)));
        var box = Assert.Single(graph.Boxes);
        Assert.Equal("hr-db · database", box.Label);
        Assert.Equal(["Employee", "Designation"], box.Things);
    }

    private static readonly OntologySuggestion[] Suggested =
    [
        new(OntologySuggestionKind.Identifier, "Employee", "EmpID", null, 60, 60, 0),
        new(OntologySuggestionKind.Link, "Employee", "MgrID", "Employee", 59, 9, 59) { NeedsIdentifier = "EmpID" },
        new(OntologySuggestionKind.ThingFromColumn, "Employee", "Designation", null, 60, 6, 0),
    ];

    [Fact]
    public void Build_Suggestions_AreSuggestedNodesEdgesAndAnIdChip()
    {
        var document = Read(OntologySamples.FreshHr);
        var layout = GraphLayout.Arrange(document, OntologyLayout.Empty);

        var graph = OntologyGraph.Build(document, null, layout, [], report: new OntologySampleReport([], []) { Suggestions = Suggested });

        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Edges);
        Assert.Equal(["ID? EmpID", "MgrID?", "Designation?"], graph.Guesses.Select(guess => guess.Name));
        Assert.Equal((null, null), (graph.Guesses[0].Node, graph.Guesses[0].Edge));
        Assert.Equal(("Employee", "Employee", GraphState.Suggested), (graph.Guesses[1].Edge!.Thing, graph.Guesses[1].Edge!.Target, graph.Guesses[1].Edge!.State));
        var circle = graph.Guesses[2];
        Assert.Equal(circle.Node, circle.Edge!.Target);
        Assert.False(document.Classes.ContainsKey(circle.Node!));
        Assert.NotEqual((graph.Nodes[0].X, graph.Nodes[0].Y), (circle.X, circle.Y));
        Assert.Equal("EmpID is different on all 60 rows: is it the ID?", graph.Guesses[0].Sentence);
        Assert.Equal("59 of 59 MgrID values are an EmpID: does an Employee link to an Employee? EmpID becomes the ID.", graph.Guesses[1].Sentence);
        Assert.Equal("Designation has 6 values across 60 rows: make it a thing?", circle.Sentence);
    }

    [Fact]
    public void Build_DismissedSuggestion_IsNotDrawn()
    {
        var document = Read(OntologySamples.FreshHr);
        var layout = GraphLayout.Arrange(document, OntologyLayout.Empty.Dismiss("thing:Employee.Designation").Dismiss("id:Employee.EmpID"));

        var graph = OntologyGraph.Build(document, null, layout, [], report: new OntologySampleReport([], []) { Suggestions = Suggested });

        Assert.Equal(["link:Employee.MgrID>Employee"], graph.Guesses.Select(guess => guess.Key));
    }

    [Fact]
    public void Build_TypedProposals_NewLinksAndThingsAreDrawn()
    {
        var document = Read(OntologySamples.FreshHr);
        var proposals = new[] { "make Designation a thing", "an employee reports to an employee", "confirm Employee", "call Employee Person" }.Select(line => OntologyCommands.Parse(line, document).Proposal!).ToList();

        var graph = OntologyGraph.Build(document, null, GraphLayout.Arrange(document, OntologyLayout.Empty), [], proposals: proposals);

        Assert.Equal([($"tell:{proposals[0].Id}", "Designation?"), ($"tell:{proposals[1].Id}", "reports to?")], graph.Guesses.Select(guess => (guess.Key, guess.Name)));
    }

    [Fact]
    public void Build_CollapsedBox_IsOneTileWithGatheredArrows()
    {
        var document = Read("""
            name: x
            classes:
              A: { slots: [b, c], annotations: { neurail.source: one, neurail.table: a } }
              B: { slots: [self], annotations: { neurail.source: two, neurail.table: b } }
              C: { slots: [a], annotations: { neurail.source: Two, neurail.table: c } }
            slots:
              b: { range: B }
              c: { range: C }
              a: { range: A }
              self: { range: C }
            """);
        var layout = GraphLayout.Arrange(document, OntologyLayout.Empty).Collapse("two", true);

        var graph = OntologyGraph.Build(document, null, layout, []);

        var tile = Assert.Single(graph.Tiles);
        Assert.Equal(("two", 2), (tile.Source, tile.Count));
        Assert.Equal([true, false, false], graph.Nodes.Select(node => graph.Shows(node.Thing)));
        Assert.Equal([("A", tile.Key, 2), (tile.Key, "A", 1)], graph.Bundles.Select(bundle => (bundle.From, bundle.To, bundle.Links)));
        Assert.Equal(4, graph.Edges.Count);
        Assert.Empty(OntologyGraph.Build(document, null, layout.Collapse("TWO", false), []).Tiles);
    }

    [Fact]
    public void Build_LinkToItself_IsALoopWithItsRole()
    {
        var loop = Assert.Single(Build(OntologySamples.Hr).Edges, edge => edge.Thing == edge.Target);

        Assert.Equal("Manager", loop.Role);
        Assert.Equal("Each Employee reports to one Employee, the Manager.", loop.Sentence);
    }

    [Fact]
    public void Build_TwoLinksBetweenTheSameThings_GetLanes()
    {
        var graph = Build(Read("name: x\nclasses:\n  A: { slots: [b, buyer] }\n  B: { slots: [a, self, other] }\nslots:\n  b: { range: B }\n  buyer: { range: B }\n  a: { range: A }\n  self: { range: B }\n  other: { range: B }\n"));

        Assert.Equal([("b", 0, 3), ("buyer", 1, 3), ("a", 2, 3), ("self", 0, 2), ("other", 1, 2)], graph.Edges.Select(edge => (edge.Link, edge.Lane, edge.Lanes)));
        Assert.Equal(5, graph.Edges.Select(edge => edge.Key).Distinct().Count());
    }

    [Fact]
    public void Build_Draft_IsDashedState()
    {
        var hr = OntologySamples.Hr;
        var graph = Build(hr with { Slots = hr.Slots.SetItem("manager", hr.Slots["manager"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) });

        Assert.Equal([GraphState.Confirmed, GraphState.Confirmed], graph.Nodes.Select(node => node.State));
        Assert.Equal([GraphState.Confirmed, GraphState.Draft], graph.Edges.Select(edge => edge.State));
        Assert.EndsWith("A draft.", graph.Edges[1].Label, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_DraftThing_MakesItsLinksDraftsToo_AsChatSeesThem()
    {
        var hr = OntologySamples.Hr;
        var graph = Build(hr with { Classes = hr.Classes.SetItem("Designation", hr.Classes["Designation"].WithAnnotation(OntologyAnnotations.Status, OntologyAnnotations.Draft)) });

        Assert.Equal([GraphState.Confirmed, GraphState.Draft], graph.Nodes.Select(node => node.State));
        Assert.StartsWith("Designation, draft thing", graph.Nodes[1].Label, StringComparison.Ordinal);
        Assert.Equal([GraphState.Draft, GraphState.Confirmed], graph.Edges.Select(edge => edge.State));
    }

    [Fact]
    public void Build_ThingWithoutASource_SaysNoDataYetAndIsInNoBox()
    {
        var graph = Build(Read("name: x\nclasses:\n  Department: { slots: [name] }\nslots:\n  name: {}\n"));

        Assert.Equal("no data yet", Assert.Single(graph.Nodes).Line);
        Assert.Empty(graph.Boxes);
    }

    [Fact]
    public void Build_Problems_CountOnTheirThingAndLink()
    {
        var graph = Build(OntologySamples.Hr, null,
            "classes.Employee.aliases[0]", "classes.Employee.slots[5]", "classes.Employee.manager", "slots.manager.range", "slots.salary.annotations.neurail.column", "slots.designation", "name");

        Assert.Equal([2, 0], graph.Nodes.Select(node => node.Problems));
        Assert.Equal(IssueSeverity.Warning, graph.Nodes[0].Worst);
        Assert.Equal([1, 3], graph.Edges.Select(edge => edge.Problems));
        Assert.Equal(3, graph.ProblemsOf(OntologySelection.OfLink("Employee", "manager")).Count());
    }

    [Fact]
    public void Build_DefaultWordings_BelongsToHasIsLinkedTo()
    {
        var hr = OntologySamples.Hr;
        var graph = Build(hr with { Slots = new OntologyMap<OntologySlot>(hr.Slots.Select(pair => new KeyValuePair<string, OntologySlot>(pair.Key, pair.Value with { Title = null }))) });
        var invoices = Build(Read(Fixtures.ReadOntology("invoices.ontology.yaml")));

        Assert.Equal(["has", "is linked to"], graph.Edges.Select(edge => edge.Wording));
        Assert.Contains(invoices.Edges, edge => edge.Wording == "belongs to");
    }

    [Fact]
    public void Build_SuggestedTablesNotOnTheMap_AreTheBoxsMore()
    {
        var suggested = Read("""
            name: hr
            classes:
              Staff: { annotations: { neurail.source: hr-db, neurail.table: employees } }
              Offices: { annotations: { neurail.source: hr-db, neurail.table: Offices } }
              Leave: { annotations: { neurail.source: HR-DB, neurail.table: Leave } }
              Other: { annotations: { neurail.source: elsewhere, neurail.table: T } }
            """);

        Assert.Equal(2, Assert.Single(Build(OntologySamples.Hr, suggested).Boxes).More);
    }

    [Fact]
    public void Build_NamesWithSpacesAndOtherScripts_AreKept()
    {
        var graph = Build(Read(Fixtures.ReadOntology("kitchen-sink.ontology.yaml")));

        Assert.Contains(graph.Nodes, node => node.Thing == "Ünïcode thing");
    }

    [Fact]
    public void Build_IsA_IsAThinArrowWithNoDetails()
    {
        var edge = Assert.Single(Build(Read(Fixtures.ReadOntology("kitchen-sink.ontology.yaml"))).Edges, edge => edge.Kind == GraphEdgeKind.IsA);

        Assert.Equal(("Supplier", "Party", "is a kind of", "Each Supplier is a kind of Party."), (edge.Thing, edge.Target, edge.Wording, edge.Sentence));
    }

    [Fact]
    public void Build_AStoresFilesAndDocuments_SayWhichTheyAre()
    {
        var graph = Build(Read("""
            name: x
            classes:
              Order: { annotations: { neurail.source: "$store:Data", neurail.table: "book.xlsx#Orders" } }
              Contract: { annotations: { neurail.source: "$store:Contracts" } }
            """));

        Assert.Equal(["Data · files", "Contracts · documents"], graph.Boxes.Select(box => box.Label));
    }

    [Fact]
    public void Parts_NamesWithDots_TheLongestNameThatFitsWins()
    {
        var parts = new OntologyParts(Read("name: x\nclasses:\n  a: { slots: [s] }\n  a.b: { slots: [s] }\nslots:\n  s: {}\n"));

        Assert.Equal([OntologySelection.OfThing("a.b")], parts.At("classes.a.b.annotations"));
        Assert.Equal([OntologySelection.OfThing("a")], parts.At("classes.a.slots[0]"));
        Assert.Equal([OntologySelection.OfThing("a"), OntologySelection.OfThing("a.b")], parts.At("slots.s"));
        Assert.Empty(parts.At("classes.ab"));
        Assert.Empty(parts.At(null));
    }

    [Fact]
    public void Selection_IsIn_FollowsTheDocument()
    {
        Assert.True(OntologySelection.OfLink("Employee", "manager").IsIn(OntologySamples.Hr));
        Assert.False(OntologySelection.OfLink("Employee", "salary").IsIn(OntologySamples.Hr));
        Assert.False(OntologySelection.OfThing("Nobody").IsIn(OntologySamples.Hr));
        Assert.True(OntologySelection.Whole.IsIn(OntologyDocument.Empty));
    }
}
