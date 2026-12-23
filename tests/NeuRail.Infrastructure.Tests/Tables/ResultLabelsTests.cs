using NeuRail.Core.Data;
using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>A written query's result labelled by where its values come from (iteration 2 audit, DEC-079).</summary>
public sealed class ResultLabelsTests
{
    private static readonly HashSet<string> Secret = new(["email"], StringComparer.OrdinalIgnoreCase);

    [Theory]
    [InlineData("SELECT TOP 5 email AS name, id FROM customers", new[] { true, false })]
    [InlineData("SELECT TOP (@p1) PERCENT WITH TIES name, [EMAIL] FROM customers ORDER BY id", new[] { false, true })]
    [InlineData("SELECT DISTINCT upper(c.email), id FROM customers c", new[] { true, false })]
    [InlineData("SELECT ALL id, email INTO #copy FROM customers", new[] { false, true })]
    [InlineData("SELECT id, lower(email) OVER (PARTITION BY id) AS e;", new[] { false, true })]
    [InlineData("SELECT \"email\" AS name, id, customers.\"email\" FROM customers", new[] { true, false, true })]
    [InlineData("SELECT id, name FROM customers", new[] { false, false })]
    [InlineData("SELECT id FROM customers UNION SELECT email FROM customers", new[] { true, true })]
    [InlineData("SELECT id, email FROM customers", new[] { true, true, true })]
    public void MarkConfidential_ByTheSelectList(string sql, bool[] confidential)
    {
        var table = new Table("t", [.. confidential.Select((_, i) => new TableColumn($"c{i}", ColumnType.Text))], []);

        var labelled = ResultLabels.MarkConfidential(table, new SqlServerQueryDialect().Analyze(sql).Tokens, Secret);

        Assert.Equal(confidential, labelled.Columns.Select(column => column.Sensitivity == Sensitivity.Confidential));
    }

    [Theory]
    [InlineData("SELECT * FROM customers", "id,email,name", "email")]
    [InlineData("SELECT c.*, o.* FROM customers c JOIN orders o ON o.id = c.id", "id,email,id_2,email_2", "email,email_2")]
    [InlineData("SELECT upper(email) AS a, *, email AS b, id AS c FROM customers", "a,id,email,b,c", "a,email,b")]
    [InlineData("SELECT o.*, email AS b, c.* FROM customers c, orders o", "id,b,id_2", "id,b,id_2")]
    [InlineData("SELECT * FROM (SELECT * FROM customers) AS c", "id,x", "id,x")]
    [InlineData("SELECT * FROM customers FOR JSON AUTO", "json", "json")]
    [InlineData("SELECT TOP 5 * FROM customers", "id,email", "email")]
    [InlineData("SELECT COUNT(*) AS n, id * 2 AS twice FROM customers", "n,twice", "")]
    public void MarkConfidential_Star_ByTheNamesItGives(string sql, string columns, string confidential)
    {
        var table = new Table("t", [.. columns.Split(',').Select(name => new TableColumn(name, ColumnType.Text))], []);

        var labelled = ResultLabels.MarkConfidential(table, new SqlServerQueryDialect().Analyze(sql).Tokens, Secret);

        Assert.Equal(confidential, string.Join(',', labelled.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name)));
    }

    [Theory]
    [InlineData("SELECT j.value AS c FROM customers p, json_each(json_array(p.email)) j", true)]
    [InlineData("SELECT v.x FROM customers p CROSS APPLY (VALUES (p.email)) v(x)", true)]
    [InlineData("SELECT s.value FROM a JOIN customers p ON a.id = p.id CROSS APPLY STRING_SPLIT(p.email, ',') s", true)]
    [InlineData("SELECT s.value FROM a JOIN customers p ON (a.id = p.id), json_each(p.email) s", true)]
    [InlineData("SELECT t.c FROM customers p CROSS APPLY p.email.nodes('/a') t(c)", true)]
    [InlineData("SELECT a FROM customers PIVOT (MAX(email) FOR city IN ([a], [b])) q", true)]
    [InlineData("SELECT v FROM customers UNPIVOT (v FOR k IN (email, name)) q", true)]
    [InlineData("SELECT o.id FROM orders o JOIN customers c ON (c.email = o.email AND lower(c.email) <> '') WHERE lower(c.email) = 'a'", false)]
    [InlineData("SELECT o.id FROM orders o JOIN customers c USING (email)", false)]
    [InlineData("SELECT v.x FROM customers AS using CROSS APPLY (VALUES (using.email)) v(x)", true)]
    [InlineData("SELECT $ROWGUID AS x FROM customers", true)]
    public void MarkConfidential_AColumnFromHandsOn_IsFollowed(string sql, bool confidential)
    {
        var table = new Table("t", [new TableColumn("c0", ColumnType.Text)], []);
        IQueryDialect dialect = sql.Contains("json_each", StringComparison.Ordinal) ? new SqliteQueryDialect() : new SqlServerQueryDialect();

        var labelled = ResultLabels.MarkConfidential(table, dialect.Analyze(sql).Tokens, new HashSet<string>(Secret, StringComparer.OrdinalIgnoreCase) { "$ROWGUID" });

        Assert.Equal(confidential, labelled.Columns[0].Sensitivity == Sensitivity.Confidential);
    }

    [Theory]
    [InlineData("SELECT *, id IS DISTINCT FROM 0 AS a, email AS b FROM customers", "id,a,b", "b")]
    [InlineData("SELECT top, email AS c, p.*, id FROM customers p", "top,c,x,id", "c")]
    [InlineData("SELECT id IS NOT DISTINCT FROM email AS a, id AS b FROM customers", "a,b", "a")]
    public void MarkConfidential_WordsThatLookLikeClauses_KeepTheItemsInPlace(string sql, string columns, string confidential)
    {
        var table = new Table("t", [.. columns.Split(',').Select(name => new TableColumn(name, ColumnType.Text))], []);

        var labelled = ResultLabels.MarkConfidential(table, new SqliteQueryDialect().Analyze(sql).Tokens, Secret);

        Assert.Equal(confidential, string.Join(',', labelled.Columns.Where(column => column.Sensitivity == Sensitivity.Confidential).Select(column => column.Name)));
    }

    [Fact]
    public void MarkConfidential_StarOverTheColumnLimit_TrustsNoPlace()
    {
        var table = new Table("t", [.. Enumerable.Range(0, TableLimits.MaxColumns).Select(i => new TableColumn($"c{i}", ColumnType.Text))], []);

        var labelled = ResultLabels.MarkConfidential(table, new SqliteQueryDialect().Analyze("SELECT *, email AS x, id AS y FROM wide").Tokens, Secret);

        Assert.All(labelled.Columns, column => Assert.Equal(Sensitivity.Confidential, column.Sensitivity));
    }

    [Theory]
    [InlineData("SELECT COUNT(email) FROM customers", true, false)]
    [InlineData("SELECT count(DISTINCT email) AS n FROM customers", true, false)]
    [InlineData("SELECT COUNT(email) FROM customers", false, true)]
    [InlineData("SELECT COUNT(email) || email FROM customers", true, true)]
    [InlineData("SELECT COUNT(id) + max(email) AS n FROM customers", true, true)]
    [InlineData("SELECT max(email) FROM customers", true, true)]
    [InlineData("SELECT c.'email' AS x FROM customers c", true, true)]
    [InlineData("SELECT c . /* no */ 'email' FROM customers c", true, true)]
    public void MarkConfidential_Count_ShowsOnlyWhenAskedAndAlone(string sql, bool showCounts, bool confidential)
    {
        var table = new Table("t", [new TableColumn("c0", ColumnType.Text)], []);

        var labelled = ResultLabels.MarkConfidential(table, new SqliteQueryDialect().Analyze(sql).Tokens, Secret, showCounts);

        Assert.Equal(confidential, labelled.Columns[0].Sensitivity == Sensitivity.Confidential);
    }

    [Theory]
    [InlineData("SELECT email FROM customers", false)]
    [InlineData("SELECT id FROM customers", true)]
    public void MarkConfidential_NoConfidentialColumnNamed_SameTable(string sql, bool withSecret)
    {
        var table = new Table("t", [new TableColumn("c0", ColumnType.Text)], []);

        var labelled = ResultLabels.MarkConfidential(table, new SqliteQueryDialect().Analyze(sql).Tokens, withSecret ? Secret : new HashSet<string>());

        Assert.Same(table, labelled);
    }
}
