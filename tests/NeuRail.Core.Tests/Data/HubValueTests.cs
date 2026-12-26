using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Core.Tests.Data;

/// <summary>What a Hub gives the outputs linked to it (R10.9, DEC-173): names of what is linked, and no way to read it as text.</summary>
public sealed class HubValueTests
{
    [Fact]
    public void DataType_Hub_IsBuiltInAndLinksOnlyToAHubInput()
    {
        Assert.Equal(("hub", typeof(HubValue), "Hub"), (BuiltInDataTypes.Hub.Id, BuiltInDataTypes.Hub.ClrType, BuiltInDataTypes.Hub.Name));
        Assert.Same(BuiltInDataTypes.Hub, DataTypeRegistry.Default.FindById("hub"));
        Assert.Same(BuiltInDataTypes.Hub, DataTypeRegistry.Default.Find(typeof(HubValue)));
        Assert.True(DataTypeRegistry.Default.CanLink("hub", "hub"));

        // No converter: a Hub can't be linked where text is read, so what it names reaches a model only through a widget made for it.
        Assert.All(
            DataTypeRegistry.Default.DataTypes.Where(type => type.Id != "hub"),
            type => Assert.False(DataTypeRegistry.Default.CanLink("hub", type.Id) || DataTypeRegistry.Default.CanLink(type.Id, "hub"), type.Id));
    }

    [Fact]
    public void ToString_NothingLinked_SaysSo()
    {
        var hub = new HubValue();

        Assert.Equal("Nothing is linked", hub.ToString());
        Assert.False(hub.HasSources);
        Assert.Empty(hub.Tables);
        Assert.Empty(hub.Data);
        Assert.Empty(hub.Knowledge);
        Assert.Empty(hub.Context);
    }

    [Fact]
    public void ToString_EverythingLinked_CountsItWithoutItsContent()
    {
        var hub = new HubValue
        {
            Agent = "Analyst",
            Brief = "The bonus is secret-brief.",
            Tables = [new TableSource("HR", "Employees"), new TableSource("HR", "Departments")],
            Data = [new Table("Totals", [new TableColumn("Department", ColumnType.Text)], [["secret-row"]])],
            Knowledge = [new Knowledge("Contracts", string.Empty, [])],
            Blueprint = new OntologyDocument { Name = "HR" },
            Context = ["secret-text"],
        };

        Assert.Equal("Agent Analyst · a Brief · 3 tables · 1 knowledge source · Blueprint HR · 1 text", hub.ToString());
        Assert.DoesNotContain("secret", hub.ToString(), StringComparison.Ordinal);
        Assert.True(hub.HasSources);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void HasSources_ATableOrKnowledge_IsTrue(bool table, bool data, bool knowledge)
    {
        var hub = new HubValue
        {
            Tables = table ? [new TableSource("HR", "Employees")] : [],
            Data = data ? [new Table("T", [], [])] : [],
            Knowledge = knowledge ? [new Knowledge("K", string.Empty, [])] : [],
        };

        Assert.True(hub.HasSources);
        Assert.False(new HubValue { Agent = "A", Brief = "B", Context = ["C"], Blueprint = new OntologyDocument() }.HasSources);
    }

    [Fact]
    public void ToString_ABlueprintWithoutAName_IsStillCounted() =>
        Assert.Equal("1 table · a Blueprint", new HubValue { Agent = " ", Blueprint = new OntologyDocument(), Data = [new Table("T", [], [])] }.ToString());
}
