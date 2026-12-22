using NeuRail.Core.Ontology;
using NeuRail.Web.Api;

namespace NeuRail.Web.Tests.Api;

/// <summary>What a save lowers (M11.2d): each column's label, by the table it is in.</summary>
public sealed class OntologyLabelsTests
{
    [Theory]
    [InlineData("$store:Data", "jan.csv", "feb.csv")]
    [InlineData("$store:Data", "jan.xlsx#Orders", "feb.xlsx#Orders")]
    [InlineData("shop", "dbo.jan", "dbo.feb")]
    public void Lowered_TablesWhoseNamesEndAlike_AreToldApart(string source, string first, string second)
    {
        var lowered = OntologyLabels.Lowered(Document("confidential"), Document("internal"));

        Assert.Equal("Jan.jan_notes confidential → internal", Assert.Single(lowered).Change);

        OntologyDocument Document(string january) => new()
        {
            Classes = OntologyMap.Of(("Jan", Thing(first, "jan_notes")), ("Feb", Thing(second, "feb_notes"))),
            Slots = OntologyMap.Of(("jan_notes", Notes(january)), ("feb_notes", Notes("confidential"))),
        };

        OntologyClass Thing(string table, string detail) => new()
        {
            Slots = [detail],
            Annotations = OntologyMap.Of((OntologyAnnotations.Source, OntologyValue.Of(source)), (OntologyAnnotations.Table, OntologyValue.Of(table))),
        };

        static OntologySlot Notes(string label) => new()
        {
            Annotations = OntologyMap.Of((OntologyAnnotations.Column, OntologyValue.Of("notes")), (OntologyAnnotations.Sensitivity, OntologyValue.Of(label))),
        };
    }
}
