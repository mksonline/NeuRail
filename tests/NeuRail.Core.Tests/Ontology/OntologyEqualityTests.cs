using NeuRail.Core.Ontology;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>
/// Value equality of the ontology model: two parts are equal only when every field is, which Compare with suggested
/// and the round-trip tests rely on.
/// </summary>
public sealed class OntologyEqualityTests
{
    private static readonly OntologyMap<OntologyValue> Kept = OntologyMap.Of(("see_also", OntologyValue.Of("x")));

    private static readonly OntologyDocument Document = new()
    {
        Id = "https://neurail.local/onto/a",
        Name = "a",
        Description = "A",
        Imports = ["linkml:types"],
        DefaultRange = "string",
        Classes = OntologyMap.Of(("Thing", new OntologyClass())),
        Slots = OntologyMap.Of(("id", new OntologySlot { Identifier = true })),
        Types = OntologyMap.Of(("money", new OntologyType { TypeOf = "decimal" })),
        Enums = OntologyMap.Of(("status", new OntologyEnum())),
        Extra = Kept,
    };

    public static TheoryData<OntologyDocument> ChangedDocuments => new(
        Document with { Id = "https://neurail.local/onto/b" },
        Document with { Name = "b" },
        Document with { Description = "B" },
        Document with { Imports = [] },
        Document with { DefaultRange = "integer" },
        Document with { Classes = OntologyMap<OntologyClass>.Empty },
        Document with { Slots = OntologyMap<OntologySlot>.Empty },
        Document with { Types = OntologyMap<OntologyType>.Empty },
        Document with { Enums = OntologyMap<OntologyEnum>.Empty },
        Document with { Extra = OntologyMap<OntologyValue>.Empty });

    [Fact]
    public void Document_SameFields_IsEqual()
    {
        var copy = Document with { Imports = ["linkml:types"] };

        Assert.Equal(Document, copy);
        Assert.Equal(Document.GetHashCode(), copy.GetHashCode());
        Assert.False(Document.Equals(null));
    }

    [Theory]
    [MemberData(nameof(ChangedDocuments))]
    public void Document_OneFieldDiffers_IsNotEqual(OntologyDocument changed) => Assert.NotEqual(Document, changed);

    [Fact]
    public void Type_EachFieldCounts()
    {
        var type = new OntologyType { Description = "Money", TypeOf = "decimal", Uri = "xsd:decimal", Pattern = "^[0-9]+$", Extra = Kept };

        Assert.Equal(type, type with { });
        Assert.Equal(type.GetHashCode(), (type with { }).GetHashCode());
        Assert.False(type.Equals(null));
        Assert.NotEqual(type, type with { Description = "Cash" });
        Assert.NotEqual(type, type with { TypeOf = "float" });
        Assert.NotEqual(type, type with { Uri = "xsd:float" });
        Assert.NotEqual(type, type with { Pattern = null });
        Assert.NotEqual(type, type with { Extra = OntologyMap<OntologyValue>.Empty });
    }

    [Fact]
    public void Enum_EachFieldCounts()
    {
        var values = OntologyMap.Of(("paid", new OntologyPermissibleValue { Description = "Paid", Extra = Kept }));
        var status = new OntologyEnum { Description = "Status", PermissibleValues = values, Extra = Kept };

        Assert.Equal(status, status with { });
        Assert.Equal(status.GetHashCode(), (status with { }).GetHashCode());
        Assert.False(status.Equals(null));
        Assert.NotEqual(status, status with { Description = "State" });
        Assert.NotEqual(status, status with { PermissibleValues = OntologyMap<OntologyPermissibleValue>.Empty });
        Assert.NotEqual(status, status with { Extra = OntologyMap<OntologyValue>.Empty });
    }

    [Fact]
    public void PermissibleValue_EachFieldCounts()
    {
        var paid = new OntologyPermissibleValue { Description = "Paid", Extra = Kept };

        Assert.Equal(paid, paid with { });
        Assert.Equal(paid.GetHashCode(), (paid with { }).GetHashCode());
        Assert.False(paid.Equals(null));
        Assert.NotEqual(paid, paid with { Description = "Settled" });
        Assert.NotEqual(paid, paid with { Extra = OntologyMap<OntologyValue>.Empty });
    }
}
