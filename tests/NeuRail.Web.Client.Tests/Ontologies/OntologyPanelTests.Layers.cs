using Bunit;
using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Ontologies;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <content>What people said on the map's sources (R6.12): what counts is shown, with who said it, and the text stays the map's own.</content>
public sealed partial class OntologyPanelTests
{
    private const string Map = """
        name: Hr
        classes:
          Employee:
            slots: [id, email, team, department]
            annotations: { neurail.source: hr-db, neurail.table: Employees, neurail.status: confirmed }
          Department:
            slots: [id, title]
            annotations: { neurail.source: hr-db, neurail.table: Departments, neurail.status: confirmed }
        slots:
          id: { identifier: true }
          email: {}
          team: {}
          title: {}
          department: { range: Department, annotations: { neurail.column: DeptID, neurail.status: confirmed } }
        """;

    private const string Lowered = "{ annotations: { neurail.sensitivity: internal, neurail.sensitivity_override: { from: confidential, reason: only test data } } }";

    private static string Said(string about, string table = "Employees", string more = "") =>
        $"classes:\n  X:\n    slots: [{string.Join(", ", about.Split('\n').Select(line => line[..line.IndexOf(':', StringComparison.Ordinal)]))}]\n    slot_usage:\n      {about.ReplaceLineEndings("\n      ")}\n    annotations: {{ neurail.source: hr-db, neurail.table: {table}{more} }}\n";

    private GraphNode Node(string thing) => _picture.Graph!.Nodes.Single(node => node.Thing == thing);

    [Fact]
    public void Graph_LoweredOnTheSource_HasNoLock()
    {
        Show(Map);
        Assert.True(Node("Employee").Locked);

        Show(Map, layers: Said("email: " + Lowered));

        Assert.False(Node("Employee").Locked);
        Assert.Null(Node("Employee").Change);
    }

    [Fact]
    public void Graph_TurnedOffOnTheSource_IsDashed()
    {
        Show(Map, layers: Said("DeptID: { annotations: { neurail.status: draft } }"));
        Assert.Equal((GraphState.Confirmed, GraphState.Draft), (Node("Employee").State, _picture.Graph!.Edges.Single().State));

        Show(Map, layers: Said("title: {}", "Departments", ", neurail.status: draft"));
        Assert.Equal((GraphState.Confirmed, GraphState.Draft, GraphState.Draft), (Node("Employee").State, Node("Department").State, _picture.Graph!.Edges.Single().State));
    }

    [Fact]
    public void Graph_LayersThatArriveLater_AreDrawn()
    {
        Show(Map);

        _model.UseSuggested(Dto(Map, layers: Said("email: " + Lowered)));
        _picture.Update(_model);

        Assert.False(Node("Employee").Locked);
    }

    [Fact]
    public void Panel_SaysWhichSourceSaidIt()
    {
        var cut = Show(Map, OntologySelection.OfThing("Employee"), layers: Said("email: " + Lowered + "\nteam: { description: Where they sit, annotations: { neurail.sensitivity: confidential } }", more: ", x: y").Replace("slots:", "description: One colleague\n    slots:", StringComparison.Ordinal));

        Assert.Contains("hr-db says: One colleague", cut.Find("#thing-said").TextContent, StringComparison.Ordinal);
        cut.On("#detail-email", each => each.Click());
        Assert.Contains("hr-db says this may be shown: only test data", cut.Find("#detail-said").TextContent, StringComparison.Ordinal);
        Assert.False(cut.Find("#detail-confidential").HasAttribute("checked"));
        cut.On("#detail-team", each => each.Click());
        Assert.Contains("hr-db says this is Confidential", cut.Find("#detail-said").TextContent, StringComparison.Ordinal);
        Assert.Contains("hr-db says: Where they sit", cut.Find("#detail-said").TextContent, StringComparison.Ordinal);
        // The map can't undo what its source says, so the box can't be cleared here.
        Assert.True(cut.Find("#detail-confidential").HasAttribute("checked"));
        Assert.True(cut.Find("#detail-confidential").HasAttribute("disabled"));
        cut.On("#detail-id", each => each.Click());
        Assert.Empty(cut.FindAll("#detail-said"));
    }

    [Fact]
    public void Panel_TurnedOffOnTheSource_SaysSoAndCantBeTurnedOnHere()
    {
        var cut = Show(Map, OntologySelection.OfThing("Employee"), layers: Said("team: { annotations: { neurail.status: draft } }\nDeptID: { annotations: { neurail.status: draft } }"));

        cut.On("#detail-team", each => each.Click());
        Assert.Contains("hr-db turned this off", cut.Find("#detail-said").TextContent, StringComparison.Ordinal);
        Assert.Equal((false, true), (cut.Find("#detail-usable").HasAttribute("checked"), cut.Find("#detail-usable").HasAttribute("disabled")));

        Select(cut, OntologySelection.OfLink("Employee", "department"));
        Assert.Contains("hr-db turned its column off", cut.Find("#link-state").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Panel_ATableTurnedOff_SaysChatIgnoresIt()
    {
        var cut = Show(Map, OntologySelection.OfThing("Department"), layers: Said("title: {}", "Departments", ", neurail.status: draft"));

        Assert.Contains("hr-db turned it off", cut.Find("#thing-state").TextContent, StringComparison.Ordinal);
        Select(cut, OntologySelection.Whole);
        Assert.Equal("Chat understands 1 of 2 things", cut.Find("#overview-coverage").TextContent);
    }

    [Fact]
    public void Yaml_ShowsOnlyWhatTheMapSays()
    {
        var cut = Show(Map, OntologySelection.OfThing("Employee"), layers: Said("email: " + Lowered));

        Assert.Equal(Map, _model.Text);
        cut.On("#detail-team", each => each.Click());
        cut.On("#detail-confidential", each => each.Change(true));

        Assert.Equal("confidential", _model.Document!.SlotOf("Employee", "team")!.Annotation(OntologyAnnotations.Sensitivity));
        Assert.DoesNotContain("only test data", _model.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Question_ASourceTurnedOff_IsNotUsed()
    {
        Show(Map, layers: Said("title: {}", "Departments", ", neurail.status: draft"));

        Assert.Equal(["Employee"], QuestionPreview.Of(_model.Effective!, "employees by department").Things);
    }
}
