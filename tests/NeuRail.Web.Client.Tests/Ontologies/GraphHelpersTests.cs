using System.Globalization;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>Search, the arrow keys and the colours of the graph (M18.2).</summary>
public sealed class GraphHelpersTests
{
    [Theory]
    [InlineData("boss", "Employee · manager", "boss")]
    [InlineData("line man", "Employee · manager", "line manager")]
    [InlineData("reports", "Employee · manager", "reports to")]
    [InlineData("STAFF", "Employee", "staff")]
    [InlineData("mgr", "Employee · manager", "MgrID")]
    [InlineData("number", "Employee · emp_id", "employee number")]
    [InlineData("name", "Employee · first_name", "first_name")]
    [InlineData("empl", "Employee", "Employee")]
    public void Find_TheStartOfAWord_FindsNamesAliasesColumnsAndWordings(string text, string title, string matched)
    {
        var hit = GraphSearch.Find(OntologySamples.Hr, text)[0];

        Assert.Equal((title, matched), (hit.Title, hit.Matched));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ?")]
    [InlineData("anager")]
    [InlineData("employee zebra")]
    public void Find_NothingThatStartsSo_IsEmpty(string text) => Assert.Empty(GraphSearch.Find(OntologySamples.Hr, text));

    [Fact]
    public void Find_ALinksHit_SelectsTheLinkAndADetailsItsThing()
    {
        Assert.Equal(OntologySelection.OfLink("Employee", "manager"), GraphSearch.Find(OntologySamples.Hr, "boss")[0].Selection);
        Assert.Equal(OntologySelection.OfThing("Employee"), GraphSearch.Find(OntologySamples.Hr, "salary")[0].Selection);
        Assert.Equal(GraphSearch.MaxHits, GraphSearch.Find(OntologySamples.Big(50, 0), "thing").Count);
    }

    [Theory]
    [InlineData(GraphDirection.Right, "Right")]
    [InlineData(GraphDirection.Left, "Left")]
    [InlineData(GraphDirection.Up, "Up")]
    [InlineData(GraphDirection.Down, "Down")]
    public void Next_TheNearestCircleThatWay(GraphDirection direction, string expected)
    {
        GraphNode[] nodes = [Node("Middle", 0, 0), Node("Right", 240, 24), Node("Far", 480, 0), Node("Left", -240, 0), Node("Up", 24, -168), Node("Down", 0, 168)];

        Assert.Equal(expected, GraphNavigation.Next(nodes, [], "Middle", direction));
        Assert.Null(GraphNavigation.Next(nodes, [], "Far", GraphDirection.Right));
        Assert.Null(GraphNavigation.Next(nodes, [], "Nobody", GraphDirection.Right));
    }

    [Fact]
    public void Next_ALinkedCircleAboutAsNear_ComesFirst()
    {
        GraphNode[] nodes = [Node("A", 0, 0), Node("B", 240, 0), Node("C", 264, 24)];
        var edge = new GraphEdge(GraphEdgeKind.Link, "C", "a", "A", "belongs to", null, string.Empty, GraphState.Confirmed, 0, 1, 0);

        Assert.Equal("C", GraphNavigation.Next(nodes, [edge], "A", GraphDirection.Right));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fill_EveryColour_KeepsItsTextReadable(bool dark)
    {
        for (var colour = 0; colour < ThingColours.Count; colour++)
        {
            var contrast = Contrast(ThingColours.Fill(colour, dark), ThingColours.Text(dark));
            Assert.True(contrast >= 4.5, $"{ThingColours.Names[colour]}: {contrast:0.0}");
        }

        Assert.Equal(OntologyLayout.Colours, Enumerable.Range(0, ThingColours.Count).Select(colour => ThingColours.Fill(colour, dark)).Distinct().Count());
        Assert.Equal(ThingColours.Fill(7, dark), ThingColours.Fill(-1, dark));
    }

    private static GraphNode Node(string thing, double x, double y) => new(thing, x, y, 52, 0, null, GraphState.Confirmed, string.Empty, false, 0, null);

    // WCAG 2's contrast ratio.
    private static double Contrast(string a, string b)
    {
        var (first, second) = (Luminance(a), Luminance(b));
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static double Luminance(string colour)
    {
        double Channel(int at)
        {
            var value = int.Parse(colour.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }
}
