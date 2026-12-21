using NeuRail.Core.Data;
using NeuRail.Widgets.Data;

namespace NeuRail.Widgets.Tests.Data;

/// <summary>How Extract reads and checks the model's JSON, field by field, before a retry lists the problems.</summary>
public sealed class ExtractReplyTests
{
    private static readonly ExtractField[] Fields =
    [
        new("client", ColumnType.Text, string.Empty),
        new("value", ColumnType.Number, string.Empty),
        new("ends", ColumnType.Date, string.Empty),
        new("renews", ColumnType.YesNo, string.Empty),
    ];

    private static readonly string[] Lines = ["Client: Acme", "Value: CAD 12,000.00", "Ends 2027-03-31, renews automatically"];

    [Fact]
    public void Parse_FencedReplyWithEveryType_ReadsTheValuesAndTheirLines()
    {
        const string reply = "```json\n{\"rows\":[{\"client\":{\"value\":\" Acme \",\"line\":1},\"value\":{\"value\":\"12000\",\"line\":2},"
            + "\"ends\":{\"value\":\"2027-03-31\",\"line\":3},\"renews\":{\"value\":true,\"line\":3}}]}\n```";

        var result = ExtractReply.Parse(reply, Fields, Lines, maxRows: 1);

        Assert.True(result.Readable);
        Assert.Empty(result.Problems);
        var row = Assert.Single(result.Rows);
        Assert.Equal(["Acme", 12000m, new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), true], row.Values);
        Assert.Equal([1, 2, 3, 3], row.Lines);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("{\"rows\": 3}")]
    public void Parse_ReplyThatIsntTheObjectAskedFor_IsUnreadable(string reply)
    {
        var result = ExtractReply.Parse(reply, Fields, Lines, maxRows: 1);

        Assert.False(result.Readable);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void Parse_ReplyOverTheCap_IsUnreadableWithoutBeingParsed()
    {
        var result = ExtractReply.Parse(new string(' ', ExtractReply.MaxReplyLength + 1), Fields, Lines, maxRows: 1);

        Assert.False(result.Readable);
        Assert.Contains("longer than", Assert.Single(result.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_WrongShapes_ListsAProblemForEach()
    {
        var unknown = new string('x', 60);
        var reply = "{\"rows\":[1,{\"" + unknown + "\":{\"value\":1,\"line\":1},\"client\":\"Acme\",\"value\":{\"value\":13000,\"line\":2},"
            + "\"ends\":{\"value\":\"31/03/2027\",\"line\":3},\"renews\":{\"value\":true,\"line\":9}},{\"client\":null,\"value\":{\"value\":null}}]}";

        var result = ExtractReply.Parse(reply, Fields, Lines, maxRows: 1);

        Assert.True(result.Readable);
        Assert.Collection(
            result.Problems,
            problem => Assert.Equal("Give exactly one row for the document.", problem),
            problem => Assert.Equal("Row 1 isn't an object.", problem));
        Assert.Empty(result.Rows);

        var several = ExtractReply.Parse(reply, Fields, Lines, maxRows: 3);

        Assert.Equal(
            [
                "Row 1 isn't an object.",
                $"Row 2 has \"{unknown[..40]}…\", which isn't one of the fields.",
                "Row 2, \"client\": give {\"value\": …, \"line\": n}, or null.",
                "Row 2, \"value\": 13000 isn't on line 2. Give the line it is on, or null.",
                "Row 2, \"ends\": the value must be a date written yyyy-MM-dd, or null when the document doesn't say.",
                "Row 2, \"renews\": \"line\" must be the number of the line the value is on, from 1 to 3.",
            ],
            several.Problems);
        Assert.Equal(2, several.Rows.Count);
        Assert.All(several.Rows, row => Assert.All(row.Values, Assert.Null));
    }

    [Theory]
    [InlineData("12000", "CAD 12,000.00", true)]
    [InlineData("-20.50", "Credit (20.5)", true)]
    [InlineData("13000", "CAD 12,000.00", false)]
    [InlineData("0", "no digits", false)]
    public void OnLine_ChecksTheDigitsAreWrittenOnTheLine(string number, string line, bool expected)
    {
        Assert.Equal(expected, ExtractReply.OnLine(decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture), line));
    }

    [Theory]
    [InlineData("Ends 2027-03-31.", true)]
    [InlineData("Ends 2027/03/31.", true)]
    [InlineData("Ends 31/03/2027.", true)]
    [InlineData("Ends 03/31/2027.", true)]
    [InlineData("Ends 31.03.2027.", true)]
    [InlineData("Ends 31 March 2027.", true)]
    [InlineData("Ends on the 31st of Mar 2027", false)]
    [InlineData("Ends March 31, 2027.", true)]
    [InlineData("Ends 31-Mar-27.", true)]
    [InlineData("Ends 30 March 2027.", false)]
    [InlineData("Signed 2026-03-31.", false)]
    [InlineData("Value: CAD 12,000.00", false)]
    public void DateOnLine_ChecksTheSameDayIsWrittenOnTheLine(string line, bool expected)
    {
        Assert.Equal(expected, ExtractReply.DateOnLine(new DateTimeOffset(2027, 3, 31, 0, 0, 0, TimeSpan.Zero), line));
    }

    [Fact]
    public void Parse_DateNotOnItsLine_IsLeftEmptyWithAProblem()
    {
        const string reply = "{\"rows\":[{\"ends\":{\"value\":\"2027-04-30\",\"line\":3},\"client\":{\"value\":\"Acme Corporation\",\"line\":1}}]}";

        var result = ExtractReply.Parse(reply, Fields, Lines, maxRows: 1);

        Assert.Equal("Row 1, \"ends\": 2027-04-30 isn't written on line 3. Give the line the date is on, or null.", Assert.Single(result.Problems));
        Assert.Equal(["Acme Corporation", null, null, null], Assert.Single(result.Rows).Values);
    }
}
