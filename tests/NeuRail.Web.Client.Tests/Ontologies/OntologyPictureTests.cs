using NeuRail.Core.Ontology;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Ontologies;

namespace NeuRail.Web.Client.Tests.Ontologies;

/// <summary>The picture follows a thing by where it lives, not by its name (R6.10, M20).</summary>
public sealed class OntologyPictureTests
{
    private const string Two = """
        name: Hr
        classes:
          Employee: { slots: [id], annotations: { neurail.source: hr-db, neurail.table: Employees } }
          Team: { slots: [id], annotations: { neurail.source: hr-db, neurail.table: Teams } }
        slots:
          id: { identifier: true, range: integer }
        """;

    [Fact]
    public void Read_PictureOfNamesOnly_StillPlaces()
    {
        var (model, picture) = Open(Two, """{"things":{"Employee":{"x":1000,"y":48,"colour":5}},"collapsed":[],"dismissed":[],"version":1}""");

        var place = picture.Layout.Things["Employee"];
        Assert.Equal((1000, 48, 5), (place.X, place.Y, place.Colour));

        // From now on it also says where the thing lives, and the server takes it.
        Assert.Equal(GraphLayout.Of(model.Document!, "Employee"), OntologyLayout.Read(picture.Layout.Write()).Things["Employee"].Of);
        Assert.True(OntologyLayout.TryValidate(picture.Layout.Write(), out var problem), problem);
    }

    [Fact]
    public void Picture_ThingRenamedInTheText_StaysWhereItWas()
    {
        var (model, picture) = Open(Two);
        Move(model, picture, "Employee", 2_400);

        // Letter by letter, as someone types it, and then back.
        foreach (var name in new[] { "Employe", "E", "Person", "Persons", "Employee" })
        {
            model.Edit(Two.Replace("Employee:", $"{name}:", StringComparison.Ordinal));
            picture.Update(model);

            Assert.Equal(2_400, picture.Layout.Things[name].X);
            Assert.Equal(2, picture.Layout.Things.Count);
        }
    }

    [Fact]
    public void Picture_SavedUnderAnotherName_IsFoundWhenOpened()
    {
        var (model, picture) = Open(Two);
        Move(model, picture, "Employee", 2_400);

        var (_, reopened) = Open(Two.Replace("Employee:", "Person:", StringComparison.Ordinal), picture.Kept().Write());

        Assert.Equal(2_400, reopened.Layout.Things["Person"].X);
    }

    [Fact]
    public void Picture_TwoThingsSwapNames_EachStaysWhereItWas()
    {
        var (model, picture) = Open(Two);
        Move(model, picture, "Employee", 2_400);
        Move(model, picture, "Team", 4_800);

        model.Edit(Two.Replace("Employee:", "X:", StringComparison.Ordinal).Replace("Team:", "Employee:", StringComparison.Ordinal).Replace("X:", "Team:", StringComparison.Ordinal));
        picture.Update(model);

        Assert.Equal((2_400, 4_800), (picture.Layout.Things["Team"].X, picture.Layout.Things["Employee"].X));
    }

    [Fact]
    public void Picture_TwoThingsOnOneTable_KeepTheirOwnPlaces()
    {
        var text = Two.Replace("Teams", "Employees", StringComparison.Ordinal);
        var (model, picture) = Open(text);
        Move(model, picture, "Employee", 2_400);
        Move(model, picture, "Team", 4_800);

        model.Edit(text.Replace("Team:", "Squad:", StringComparison.Ordinal));
        picture.Update(model);

        Assert.Equal((2_400, 4_800), (picture.Layout.Things["Employee"].X, picture.Layout.Things["Squad"].X));
    }

    [Fact]
    public void Picture_ThingCutAndPastedBack_FindsItsPlace()
    {
        var (model, picture) = Open(Two);
        Move(model, picture, "Team", 4_800);

        model.Edit(string.Join('\n', Two.Split('\n').Where(line => !line.Contains("Team:", StringComparison.Ordinal))));
        picture.Update(model);
        model.Edit(Two);
        picture.Update(model);

        Assert.Equal(4_800, picture.Layout.Things["Team"].X);
    }

    [Fact]
    public void Dismissed_ThingAndDetailRenamed_StaysDismissed()
    {
        var before = Read(Two);
        var after = Read(Two.Replace("Employee:", "Person:", StringComparison.Ordinal).Replace("[id]", "[number]", StringComparison.Ordinal).Replace("  id: {", "  number: { annotations: { neurail.column: id },", StringComparison.Ordinal));
        var layout = OntologyLayout.Empty.Dismiss(OntologySuggestions.KeyOf(Suggest("Employee", "id", "Team"), before));

        Assert.Empty(OntologySuggestions.Open(Report(Suggest("Person", "number", "Team")), layout, after));
        Assert.Single(OntologySuggestions.Open(Report(Suggest("Team", "number", "Person")), layout, after));
    }

    [Fact]
    public void Dismissed_OldKey_StillCounts() =>
        Assert.Empty(OntologySuggestions.Open(Report(Suggest("Employee", "id", "Team")), OntologyLayout.Empty.Dismiss("link:Employee.id>Team"), Read(Two)));

    [Theory]
    [InlineData("\"<script>\"")]
    [InlineData("\"\"")]
    [InlineData("\"0123456789abcdef0123456789abcdef0\"")]
    public void TryValidate_AHomeNeuRailDoesNotWrite_IsRefused(string of) =>
        Assert.False(OntologyLayout.TryValidate("{\"things\":{\"Employee\":{\"x\":0,\"y\":0,\"colour\":0,\"of\":" + of + "}},\"version\":1}", out _));

    private static OntologySuggestion Suggest(string thing, string detail, string target) => new(OntologySuggestionKind.Link, thing, detail, target, 10, 10, 10);

    private static OntologySampleReport Report(OntologySuggestion suggestion) => new([], []) { Suggestions = [suggestion] };

    private static OntologyDocument Read(string yaml) => OntologySerializer.Read(yaml, OntologyFormat.Yaml).Document!;

    private static (OntologyEditorModel Model, OntologyPicture Picture) Open(string text, string? layout = null)
    {
        var (model, picture) = (new OntologyEditorModel(), new OntologyPicture());
        model.Load(new OntologyDto(Guid.Empty, "Hr", null, OntologyFormat.Yaml, text, null, null, default, default, null, 1, layout));
        picture.Update(model);
        return (model, picture);
    }

    private static void Move(OntologyEditorModel model, OntologyPicture picture, string thing, double x)
    {
        model.Place(picture.Moved(thing, x, 48), $"Move {thing}");
        picture.Update(model);
    }
}
