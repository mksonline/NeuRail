using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The first layout (M18.2): where circles go before anyone moves one, and where a new one lands.</summary>
public sealed class GraphLayoutTests
{
    private static OntologyDocument HrWithDepartment =>
        OntologySamples.Hr with { Classes = OntologySamples.Hr.Classes.SetItem("Department", new OntologyClass()) };

    [Fact]
    public void Arrange_Hr_PutsDesignationRightOfEmployeeAndBlankThingsBelow()
    {
        var places = GraphLayout.Arrange(HrWithDepartment, OntologyLayout.Empty).Things;

        Assert.Equal((places["Employee"].X + GraphLayout.LayerGap, places["Employee"].Y), (places["Designation"].X, places["Designation"].Y));
        Assert.True(places["Department"].Y > places["Employee"].Y + GraphLayout.BoxEdge);
        Assert.Equal([0, 1, 2], new[] { "Employee", "Designation", "Department" }.Select(thing => places[thing].Colour));
    }

    [Fact]
    public void Arrange_IsDeterministic()
    {
        var big = OntologySamples.Big(60, 120);

        Assert.Equal(GraphLayout.Arrange(big, OntologyLayout.Empty).Write(), GraphLayout.Arrange(big, OntologyLayout.Empty).Write());
    }

    [Theory]
    [InlineData(150, 300)]
    [InlineData(500, 1_500)]
    [InlineData(40, 0)]
    public void Arrange_NoTwoThingsShareAPlace(int things, int links)
    {
        var places = GraphLayout.Arrange(OntologySamples.Big(things, links), OntologyLayout.Empty).Things;

        Assert.Equal(things, places.Count);
        Assert.Equal(things, places.Values.Select(place => (place.X, place.Y)).Distinct().Count());
    }

    [Fact]
    public void Arrange_ManyBoxes_FillRowsWithoutTouching()
    {
        var document = OntologySamples.Big(150, 300);
        var places = GraphLayout.Arrange(document, OntologyLayout.Empty).Things;

        var boxes = document.Classes.GroupBy(pair => pair.Value.Annotation(OntologyAnnotations.Source))
            .Select(group => (
                Left: group.Min(pair => places[pair.Key].X) - GraphLayout.BoxEdge, Right: group.Max(pair => places[pair.Key].X) + GraphLayout.BoxEdge,
                Top: group.Min(pair => places[pair.Key].Y) - GraphLayout.BoxTop, Bottom: group.Max(pair => places[pair.Key].Y) + GraphLayout.BoxEdge)).ToList();

        Assert.Equal(5, boxes.Count);
        Assert.All(boxes.SelectMany((one, i) => boxes.Skip(i + 1).Select(other => (one, other))), pair => Assert.True(
            pair.other.Left - pair.one.Right >= GraphLayout.BoxGap || pair.one.Left - pair.other.Right >= GraphLayout.BoxGap
            || pair.other.Top - pair.one.Bottom >= GraphLayout.BoxGap || pair.one.Top - pair.other.Bottom >= GraphLayout.BoxGap));

        // About the shape of a screen, so Fit has something to show.
        Assert.InRange((boxes.Max(box => box.Right) - boxes.Min(box => box.Left)) / (boxes.Max(box => box.Bottom) - boxes.Min(box => box.Top)), 0.8, 3);
    }

    [Fact]
    public void Arrange_SavedPlaces_AreKept()
    {
        var saved = OntologyLayout.Empty.With("Employee", new ThingPlace(1_000, 7, 5)).With("Gone", new ThingPlace(0, 0, 0));

        var places = GraphLayout.Arrange(OntologySamples.Hr, saved).Things;

        Assert.Equal(new ThingPlace(1_000, 7, 5, GraphLayout.Of(OntologySamples.Hr, "Employee")), places["Employee"]);
        Assert.Equal(2, places.Count);
    }

    [Fact]
    public void Arrange_NewThing_LandsBesideWhatItLinksTo()
    {
        var saved = OntologyLayout.Empty.With("Employee", new ThingPlace(480, 480, 0));

        var designation = GraphLayout.Arrange(OntologySamples.Hr, saved).Things["Designation"];
        var crowded = GraphLayout.Arrange(HrWithDepartment, saved.With("Department", new ThingPlace(480 + GraphLayout.LayerGap, 480, 2))).Things["Designation"];

        Assert.Equal((480 + GraphLayout.LayerGap, 480), (designation.X, designation.Y));
        Assert.Equal((480, 480 + GraphLayout.RowGap), (crowded.X, crowded.Y));
    }

    [Fact]
    public void Arrange_ManyNewThings_EachFindsAFreePlace()
    {
        var big = OntologySamples.Big(150, 300);
        var first = big.Classes.Keys.First();

        var places = GraphLayout.Arrange(big, OntologyLayout.Empty.With(first, new ThingPlace(0, 0, 0))).Things;

        Assert.Equal(150, places.Values.Select(place => (place.X, place.Y)).Distinct().Count());
    }

    [Fact]
    public void Arrange_Cycle_Ends()
    {
        var document = OntologySerializer.Read("""
            name: x
            classes:
              A: { slots: [b, a], annotations: { neurail.source: s } }
              B: { slots: [c], annotations: { neurail.source: s } }
              C: { slots: [a], annotations: { neurail.source: s } }
            slots:
              a: { range: A }
              b: { range: B }
              c: { range: C }
            """).Document!;

        var places = GraphLayout.Arrange(document, OntologyLayout.Empty).Things;

        Assert.Equal(3, places.Values.Select(place => place.X).Distinct().Count());
    }

    [Fact]
    public void Arrange_EverythingOnTheGrid() =>
        Assert.All(
            GraphLayout.Arrange(OntologySamples.Big(150, 300), OntologyLayout.Empty).Things.Values.Concat(GraphLayout.Arrange(HrWithDepartment, OntologyLayout.Empty).Things.Values),
            place => Assert.Equal((0, 0), (place.X % GraphLayout.Grid, place.Y % GraphLayout.Grid)));
}
