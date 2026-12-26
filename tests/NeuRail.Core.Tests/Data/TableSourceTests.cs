using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Data;

public sealed class TableSourceTests
{
    [Fact]
    public void StoreSource_IsAFileAndNamesTheTableInIt()
    {
        var source = new TableSource("$store:Data", "sales.csv", "Sales");

        Assert.True(source.IsFile);
        Assert.Equal("sales.csv in $store:Data", source.ToString());
        Assert.Equal("Sales", source.Ontology);
    }

    [Fact]
    public void ConnectionWithoutATable_IsNotAFileAndShowsTheConnection()
    {
        var source = new TableSource("Sales");

        Assert.False(source.IsFile);
        Assert.Equal("Sales", source.ToString());
        Assert.Null(source.Ontology);
    }

    [Fact]
    public void Query_IsCarriedWithItsValues_AndShownWithoutThem()
    {
        var source = new TableSource("Sales") { Query = new QueryText("SELECT name FROM customers WHERE id = @p1") { Parameters = new Dictionary<string, object?> { ["p1"] = 7m } } };

        Assert.Equal("a query on Sales", source.ToString());
        Assert.Equal(7m, source.Query.Parameters["p1"]);
        Assert.Null(new TableSource("Sales", "customers").Query);
    }

    [Fact]
    public void Registry_KnowsTheTableSourceType()
    {
        Assert.Same(BuiltInDataTypes.TableSource, DataTypeRegistry.Default.Find(typeof(TableSource)));
        Assert.Same(BuiltInDataTypes.TableSource, DataTypeRegistry.Default.FindById("table-source"));
    }

    [Fact]
    public void LinkMatch_RatioIsMatchedOverChecked()
    {
        Assert.Equal(0.97, new OntologyLinkMatch("Invoice", "customer", "Customer", 100, 97).Ratio, 3);
        Assert.Equal(0, new OntologyLinkMatch("Invoice", "customer", "Customer", 0, 0).Ratio);
    }

    [Fact]
    public void PeekCell_OnlyConfidentialIsMasked()
    {
        Assert.True(new OntologyPeekCell("email", OntologyPeekCell.Mask, Sensitivity.Confidential).IsMasked);
        Assert.False(new OntologyPeekCell("name", "Acme").IsMasked);
        Assert.Equal(1_000, IOntologySampleChecker.MaxRows);
        Assert.Equal(3, IOntologySampleChecker.PeekRows);
    }
}
