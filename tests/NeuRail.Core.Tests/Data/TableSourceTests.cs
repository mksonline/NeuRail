using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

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
