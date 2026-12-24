using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Tests.Descriptions;

/// <summary>Which columns a lowered tag lets show on a source with schemas, and what a review finds. Only <c>hr.pay</c>'s <c>note</c> is lowered.</summary>
public sealed class LoweredColumnsTests
{
    private static readonly SourceStructure HrPay = Structure("hr.pay", new("id", "integer"), new("note"));
    private static readonly SourceStructure SalesPay = Structure("sales.pay", new("id", "integer"), new("note"));

    [Theory]
    [InlineData("hr.pay", false, true)]
    [InlineData("HR.[pay]", false, true)]
    [InlineData("pay", false, false)]
    [InlineData("sales.pay", false, false)]
    [InlineData("gone.pay", false, false)]
    [InlineData("hr.pay", true, true)]
    [InlineData("pay", true, false)]
    public void Of_WholeRead_ShowsOnlyWhereTheNameSaysWhichTable(string named, bool isCut, bool shows)
    {
        var read = new TableRead(new Table("t", [new("id", ColumnType.Number), new("note", ColumnType.Text)], []), "db", named, null, null);

        Assert.Equal(shows, Of(read, [HrPay, SalesPay], isCut).Shown.ContainsKey(1));
    }

    [Fact]
    public void Of_BareNameWhereTablesHaveSchemas_IsMasked()
    {
        var read = new TableRead(new Table("t", [new("id", ColumnType.Number), new("note", ColumnType.Text)], []), "db", "pay", null, null);

        // The login's own pay may be a synonym of another table, which the catalog doesn't list.
        Assert.Equal(["note"], Of(read, [HrPay], isCut: false).Unknown);
        Assert.Empty(Of(read, [HrPay], isCut: false).Shown);
        Assert.Equal(Sensitivity.Internal, Of(read with { Named = "hr.pay" }, [HrPay], isCut: false).Shown[1]);

        // A synonym's rows have other columns than the table of its name.
        Assert.Empty(Of(read with { Named = "hr.pay", Table = new Table("t", [new("note", ColumnType.Text)], []) }, [HrPay], isCut: false).Shown);
    }

    [Theory]
    [InlineData("SELECT note FROM hr.pay", true)]
    [InlineData("SELECT TOP (5) p.[note] AS n FROM [hr].[pay] AS p INNER JOIN hr.staff s ON LEFT(s.code, 1) = p.id WHERE 1 = 1 OPTION (RECOMPILE)", true)]
    [InlineData("SELECT hr.pay.note FROM hr.pay JOIN hr.staff s ON pay.id = s.limit ORDER BY pay.id", true)]
    [InlineData("SELECT pay.note FROM hr.pay p JOIN hr.staff s ON s.limit = p.id JOIN sales.pay pay ON pay.id = p.id", false)]
    [InlineData("SELECT pay.note FROM hr.pay p JOIN hr.staff s ON p.id = limit JOIN sales.pay pay ON pay.id = p.id", false)]
    [InlineData("SELECT pay.note FROM hr.pay limit JOIN sales.pay pay ON 1 = 1", false)]
    [InlineData("SELECT pay.note FROM hr.pay window JOIN sales.pay pay ON 1 = 1", false)]
    [InlineData("SELECT pay.note FROM hr.pay offset, sales.pay pay", false)]
    [InlineData("SELECT pay.note FROM hr.pay p, sales.pay q", false)]
    [InlineData("SELECT s.note FROM hr.pay p JOIN hr.staff s ON 1 = 1", false)]
    [InlineData("SELECT note FROM pay", false)]
    [InlineData("SELECT note FROM other.hr.pay", false)]
    [InlineData("SELECT note FROM other..pay", false)]
    [InlineData("SELECT note FROM [hr.pay]", false)]
    [InlineData("SELECT note FROM hr.pay WITH (NOLOCK)", false)]
    [InlineData("SELECT note FROM hr.pay FOR SYSTEM_TIME ALL", false)]
    [InlineData("SELECT v.note FROM hr.pay p CROSS APPLY (VALUES (p.id)) v(note)", false)]
    [InlineData("SELECT note FROM hr.pay PIVOT (MAX(id) FOR id IN ([note])) x", false)]
    [InlineData("SELECT note = id FROM hr.pay", false)]
    [InlineData("SELECT place.note FROM hr.pay", false)]
    [InlineData("SELECT p.note.value FROM hr.pay p", false)]
    [InlineData("SELECT note COLLATE Latin1_General_BIN FROM hr.pay", false)]
    [InlineData("SELECT note FROM hr.pay, dbo.names", false)]
    [InlineData("SELECT s.note FROM hr.pay JOIN sales.pay s ON 1 = 1", false)]
    [InlineData("SELECT note", false)]
    public void Of_SqlServerSelect_ShowsAPlainColumnOfTablesTheCatalogHas(string sql, bool shows)
    {
        var read = new TableRead(new Table("t", [new("x", ColumnType.Text)], []), "db", null, new SqlServerQueryDialect().Analyze(sql).Tokens, null);

        Assert.Equal(shows, Of(read, [HrPay, SalesPay, Structure("hr.staff", new DescribedColumn("code"))], isCut: false).Shown.ContainsKey(0));
    }

    [Fact]
    public void Of_ColumnsAReadCallsAlike_EachMustBeLowered()
    {
        var table = Structure("hr.pay", new("unit note"), new("unit_note"));
        var read = new TableRead(new Table("t", [new("unit_note", ColumnType.Text), new("unit_note_2", ColumnType.Text)], []), "db", "hr.pay", null, null);

        Assert.Empty(Of(read, [table], isCut: false, "unit note").Shown);
        Assert.Equal([0, 1], Of(read, [table], isCut: false, "unit note", "unit_note").Shown.Keys.Order());
    }

    [Fact]
    public void Review_SaysWhatChangedAndNothingElse()
    {
        var edits = new SourceEdits
        {
            Place = "here",
            Columns = new Dictionary<string, ColumnEdit> { ["note"] = new() { Name = "remark" }, ["id"] = new() { Description = "The number", Kind = "integer" }, ["old"] = new() { Name = "former" } },
        };
        var now = Structure("hr.pay", new("extra"), new("note", "integer", Required: true), new("id", "integer", Key: true));

        var review = SourceReview.Of(now, edits, "there");

        Assert.True(review.Moved);
        Assert.Equal([new("note", false, null, "integer"), new("old", true, null, null)], review.Marks);
        Assert.False(SourceReview.Of(Structure("hr.pay", new("old"), new("note"), new("id", "integer")), edits, "here").IsDue);
        Assert.False(SourceReview.Of(now, SourceEdits.None, "there").IsDue);
        Assert.False(SourceReview.Of(now, SourceEdits.None with { Place = "here" }, "there").IsDue);
        Assert.False(SourceReview.Of(now, edits.Reviewed(now, "there"), "there").IsDue);
    }

    [Fact]
    public void Edits_RoundTrip()
    {
        var edits = new SourceEdits
        {
            Name = "Payment",
            Aliases = ["pay"],
            Description = "What we pay",
            Status = SourceEdits.Hidden,
            Place = "here",
            Columns = new Dictionary<string, ColumnEdit> { ["Note"] = new() { Name = "remark", Aliases = [], Label = Sensitivity.Public, From = Sensitivity.Confidential, Reason = "old", Kind = "integer" }, ["note"] = new() { Label = Sensitivity.Confidential } },
        };

        var text = edits.Write();
        var read = SourceEdits.Read(text);

        Assert.Equal(text, read.Write());
        Assert.Equal(["note"], read.Raised);
        Assert.Equal(["Note"], read.Lowered);
        Assert.True(SourceEdits.Read(SourceEdits.None.Write()).IsEmpty);
    }

    private static LoweredResult Of(TableRead read, SourceStructure[] catalog, bool isCut, params string[] lowered)
    {
        var edit = new SourceEdits { Columns = (lowered.Length == 0 ? ["note"] : lowered).ToDictionary(name => name, _ => new ColumnEdit { Label = Sensitivity.Internal, Reason = "test" }) };
        var edited = new EditedObject(OntologyTableKey.Of("db", "hr.pay"), "hr.pay", "hr.pay", edit, 1);
        return LoweredColumns.ShapeOf(read) is { } shape ? LoweredColumns.Of(read, shape, [edited], new SourceLooks([.. catalog.Select(each => new SourceLook(each, null))], isCut, "here")) : LoweredResult.None;
    }

    private static SourceStructure Structure(string name, params DescribedColumn[] columns) => new("db", name, columns, IsFile: false);
}
