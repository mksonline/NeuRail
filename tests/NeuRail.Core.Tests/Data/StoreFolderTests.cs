using NeuRail.Core.Data;
using NeuRail.Core.Ontology;

namespace NeuRail.Core.Tests.Data;

/// <summary>A store's folder as one table (Q7 of M21), and how its files' names are matched.</summary>
public sealed class StoreFolderTests
{
    [Theory]
    [InlineData("photos/", true)]
    [InlineData("/hr\\photos\\ ", true)]
    [InlineData("/", true)]
    [InlineData("photos", false)]
    [InlineData("pay.csv", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsFolder_EndsInASlash_Is(string? table, bool expected) => Assert.Equal(expected, StoreFolder.IsFolder(table));

    [Theory]
    [InlineData("book.xlsx#In / Out/")]
    [InlineData("book.xlsx#/")]
    public void Key_IsFolder_SheetNameEndingInASlash_IsNot(string table)
    {
        Assert.False(StoreFolder.IsFolder(table));
        Assert.NotNull(OntologyContextPackBuilder.QueryFor("$store:HR", table, 10)!.Sheet);
    }

    [Theory]
    [InlineData("photos", "photos/")]
    [InlineData("/hr\\photos//", "hr/photos/")]
    [InlineData("", "/")]
    public void Of_AnySpelling_HasOneSlashAtItsEnd(string path, string expected)
    {
        Assert.Equal(expected, StoreFolder.Of(path));
        Assert.Equal(expected, OntologyContextPackBuilder.QueryFor("$store:HR", expected, 10)!.Path);
    }

    [Fact]
    public void LinkKey_SameNumber_IsOneKey_AndEmptyIsNone()
    {
        Assert.All(new object[] { 7m, 7.0, 7L, 7, "7", " 7.0 ", "007" }, value => Assert.Equal("7", OntologyLinkKey.Of(value)));
        Assert.Equal("A 7", OntologyLinkKey.Of(" A 7 "));
        Assert.Equal("yes", OntologyLinkKey.Of(true), ignoreCase: true);
        Assert.Null(OntologyLinkKey.Of(null));
        Assert.Null(OntologyLinkKey.Of("  "));
    }
}
