using System.Text.Json.Nodes;
using System.Xml.Linq;
using NeuRail.Core.Data;
using NeuRail.Widgets.Data;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>Data's rows as text (R10.14): JSON and XML typed as the fields are, and the first value a document doesn't state.</summary>
public sealed class DataTextTests
{
    private static readonly Table Contracts = new(
        "Contracts",
        [new("document", ColumnType.Text), new("client", ColumnType.Text), new("value cad", ColumnType.Number), new("ends", ColumnType.Date), new("signed", ColumnType.YesNo)],
        [
            ["a.md", "Acme <&> \"Co\"", 12000.5m, new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), true],
            ["b.md", null, null, null, false],
        ]);

    [Fact]
    public void Json_Always_IsAListOfObjectsWithNumbersDatesAndNulls()
    {
        var list = JsonNode.Parse(DataText.Json(Contracts))!.AsArray();

        Assert.Equal(["document", "client", "value cad", "ends", "signed"], list[0]!.AsObject().Select(pair => pair.Key));
        Assert.Equal(("Acme <&> \"Co\"", 12000.5m, "2027-03-31", true), ((string?)list[0]!["client"], (decimal)list[0]!["value cad"]!, (string?)list[0]!["ends"], (bool)list[0]!["signed"]!));
        Assert.Null(list[1]!["client"]);
        Assert.Null(list[1]!["value cad"]);
        Assert.False((bool)list[1]!["signed"]!);
    }

    [Fact]
    public void Xml_Always_EscapesTextAndNamesAndLeavesAMissingValueEmpty()
    {
        var text = DataText.Xml(Contracts);

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", text, StringComparison.Ordinal);
        var rows = XDocument.Parse(text).Root!.Elements("row").ToList();
        Assert.Equal("Acme <&> \"Co\"", rows[0].Element("client")!.Value);
        Assert.Equal(("12000.5", "2027-03-31", "true"), (rows[0].Element("value_x0020_cad")!.Value, rows[0].Element("ends")!.Value, rows[0].Element("signed")!.Value));
        Assert.Equal((string.Empty, "false"), (rows[1].Element("client")!.Value, rows[1].Element("signed")!.Value));
    }

    [Fact]
    public void FirstEmpty_SomeValuesMissing_NamesTheFirstAndCountsTheRest()
    {
        Assert.Equal(("b.md", "client", 2), DataText.FirstEmpty(Contracts));
        Assert.Null(DataText.FirstEmpty(new Table("T", Contracts.Columns, [Contracts.Rows[0]])));
    }

    [Fact]
    public void Xml_AValueWithAControlCharacter_IsWrittenWithoutIt()
    {
        // A form feed from a scanned page: XML has no way to write it, and the text must still be read back.
        var table = new Table("T", [new("file", ColumnType.Text), new("note", ColumnType.Text)], [["a.pdf", "Page\u000C two\u0001\ttab"]]);

        var text = DataText.Xml(table);

        Assert.Equal("Page two\ttab", XDocument.Parse(text).Root!.Element("row")!.Element("note")!.Value);
    }
}
