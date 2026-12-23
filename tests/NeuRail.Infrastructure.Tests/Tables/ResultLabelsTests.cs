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
    [InlineData("SELECT email FROM customers", false)]
    [InlineData("SELECT id FROM customers", true)]
    public void MarkConfidential_NoConfidentialColumnNamed_SameTable(string sql, bool withSecret)
    {
        var table = new Table("t", [new TableColumn("c0", ColumnType.Text)], []);

        var labelled = ResultLabels.MarkConfidential(table, new SqliteQueryDialect().Analyze(sql).Tokens, withSecret ? Secret : new HashSet<string>());

        Assert.Same(table, labelled);
    }
}
