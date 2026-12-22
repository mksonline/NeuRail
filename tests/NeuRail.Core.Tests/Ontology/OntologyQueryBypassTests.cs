using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>
/// Ways around the ontology check found in M18.1's security review (DEC-130), each of which read an unconfirmed column or
/// table on a real SQLite: the rule places every name of a query, or refuses the query. The invoices ontology confirms
/// customers and invoices; <c>phone</c>, <c>date</c> and the like aren't in it, and neither is <c>payments</c>.
/// </summary>
public sealed class OntologyQueryBypassTests
{
    private const string OneCte = "WITH c AS (SELECT 1 AS one) ";

    private static readonly SqliteQueryDialect Sqlite = new();

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    // A table whose confirmed columns are named like SQL words, and one, true, that is a draft.
    private static readonly OntologyDocument Words = OntologySerializer.Read("""
        name: words
        classes:
          Shift:
            slots: [id, date, left, top, like, limit, "true"]
            annotations: { neurail.source: db, neurail.table: shifts, neurail.status: confirmed }
        slots:
          id: { identifier: true }
          date: {}
          left: {}
          top: {}
          like: {}
          limit: {}
          "true": { annotations: { neurail.status: draft } }
        """).Document!;

    private static IReadOnlyList<ValidationIssue> Check(string query, OntologyDocument? document = null) =>
        QueryGuard.Check(query, Sqlite, new QueryGuardOptions { RowsCapped = true, Rules = [new OntologyQueryRule(document ?? Invoices, document is null ? "invoices" : "db")] });

    [Theory]
    [InlineData("SELECT 'customers'/* note */.phone FROM customers")]
    [InlineData("SELECT 'customers' -- note\n . phone FROM customers")]
    [InlineData("SELECT customers./* note */'phone' FROM customers")]
    [InlineData("SELECT customers. -- note\n 'phone' FROM customers")]
    [InlineData("SELECT main.customers.phone FROM main.customers CROSS JOIN (SELECT 1 AS one) AS main")]
    [InlineData(OneCte + "SELECT main.customers.phone FROM main.customers CROSS JOIN c AS main")]
    [InlineData("SELECT (SELECT main.customers.phone FROM (SELECT 1 AS k) AS customers) FROM main.customers")]
    public void Check_NameInPieces_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData(OneCte + "SELECT x.phone FROM customers x, c x")]
    [InlineData("SELECT x.phone FROM customers x JOIN (SELECT 1 AS k) x ON 1 = 1")]
    [InlineData("SELECT customers.phone FROM customers, (SELECT 1 AS k) AS customers")]
    [InlineData("SELECT (SELECT customers.name FROM customers c) FROM payments customers")]
    [InlineData("SELECT (SELECT customers.name FROM customers c) FROM invoices customers")]
    public void Check_AliasThatMeansTwoTables_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData(OneCte + "SELECT one FROM c WINDOW payments AS (ORDER BY 1) UNION ALL SELECT payment_id FROM payments")]
    [InlineData("SELECT DISTINCT (VALUES (0) UNION SELECT group_concat(payment_id) FROM payments ORDER BY 1 DESC)")]
    [InlineData("SELECT max((VALUES (0) UNION SELECT payment_id FROM payments))")]
    [InlineData(OneCte + "SELECT payment_id FROM c JOIN c d ON 1 = 1, payments")]
    [InlineData(OneCte + "SELECT payment_id FROM c NOT INDEXED, payments")]
    [InlineData(OneCte + "SELECT payment_id FROM c date, payments")]
    [InlineData("SELECT payment_id FROM (SELECT 1 AS k) AS d JOIN (SELECT 1 AS k) AS e USING (k), payments")]
    [InlineData(OneCte + "-- \r, payments AS (SELECT 1 AS payment_id)\n SELECT payment_id FROM payments")]
    public void Check_TableOutOfTheReadersSight_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData("SELECT left FROM customers")]
    [InlineData("SELECT top FROM customers")]
    [InlineData("SELECT top date FROM customers")]
    [InlineData("SELECT partition by FROM customers")]
    [InlineData("SELECT current row FROM customers")]
    [InlineData("SELECT unbounded preceding FROM customers")]
    [InlineData("SELECT like FROM customers")]
    [InlineData("SELECT NOT like FROM customers")]
    [InlineData("SELECT name IS DISTINCT FROM NOT like FROM customers")]
    [InlineData("SELECT nulls first FROM customers")]
    [InlineData("SELECT apply FROM customers")]
    [InlineData("SELECT offset FROM customers")]
    [InlineData("SELECT interval FROM customers")]
    [InlineData("SELECT name FROM customers ORDER BY end")]
    [InlineData("SELECT name FROM customers WHERE name LIKE 'a' ESCAPE date")]
    [InlineData("SELECT name -> date FROM customers")]
    [InlineData("SELECT name FROM customers WHERE name IS DISTINCT FROM date")]
    [InlineData("WITH phone AS (SELECT 1 AS one) SELECT name IS DISTINCT FROM phone FROM customers")]
    public void Check_ColumnNamedLikeASqlWord_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData("WITH c AS (SELECT '555' AS phone) SELECT name FROM customers NATURAL JOIN c")]
    [InlineData("WITH c AS (SELECT '555' AS phone) SELECT name FROM customers NATURAL LEFT OUTER JOIN c")]
    [InlineData("WITH c AS (SELECT '555' AS phone) SELECT name FROM customers JOIN c USING (phone)")]
    public void Check_JoinThatComparesColumnsItDoesntName_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData("SELECT date, left, like FROM shifts WHERE top = 1 ORDER BY date DESC LIMIT 5 OFFSET 2")]
    [InlineData("SELECT s.date, s.left FROM shifts AS s WHERE s.id NOT LIKE 'a%' AND s.id NOT IN (1, 2)")]
    [InlineData("SELECT CASE WHEN id > 1 THEN left ELSE top END AS side FROM shifts")]
    [InlineData("SELECT sum(id) OVER (PARTITION BY left ORDER BY date ROWS BETWEEN 2 PRECEDING AND CURRENT ROW) AS s FROM shifts LIMIT 5, 10")]
    public void Check_ConfirmedColumnNamedLikeASqlWord_Passes(string query) =>
        Assert.DoesNotContain(Check(query, Words), issue => issue.Severity == IssueSeverity.Error);

    [Fact]
    public void Check_TrueAsAValueOrAsADraftColumn_ToldApart()
    {
        Assert.Empty(Check("SELECT name FROM customers WHERE TRUE"));
        Assert.Contains(Check("SELECT true FROM shifts", Words), issue => issue.Code == IssueCodes.QueryOutsideOntology);
    }

    [Theory]
    [InlineData("SELECT c.name, i.amount FROM customers AS c LEFT OUTER JOIN invoices AS i ON i.customer_id = c.id WHERE i.amount > 5 GROUP BY c.name, i.amount LIMIT 5, 10")]
    [InlineData("SELECT c.name, d.k FROM customers c CROSS JOIN (SELECT 1 AS k) d, invoices i WHERE i.customer_id = c.id")]
    [InlineData("SELECT name /* the name */ FROM customers -- every customer\n ORDER BY name")]
    [InlineData("SELECT name FROM customers WHERE name IS NOT DISTINCT FROM email")]
    [InlineData("SELECT name FROM customers UNION ALL SELECT name FROM customers")]
    public void Check_OrdinaryQuery_StillPasses(string query) =>
        Assert.DoesNotContain(Check(query), issue => issue.Severity == IssueSeverity.Error);

    [Fact]
    public void Check_TableNameThatFitsTwoTables_IsRefusedWhicheverIsConfirmed()
    {
        const string Text = """
            name: hr
            classes:
              Old:
                slots: [pay]
                annotations: { neurail.source: db, neurail.table: old.Employees, neurail.status: confirmed }
              Current:
                slots: [name]
                annotations: { neurail.source: db, neurail.table: dbo.Employees, neurail.status: STATUS }
            slots:
              pay: {}
              name: {}
            """;
        foreach (var status in new[] { "confirmed", "draft" })
        {
            var document = OntologySerializer.Read(Text.Replace("STATUS", status, StringComparison.Ordinal)).Document!;

            var issue = Assert.Single(Check("SELECT pay FROM Employees", document));

            Assert.Equal(IssueCodes.QueryOutsideOntology, issue.Code);
            Assert.Contains("schema", issue.Recommendation, StringComparison.Ordinal);
            Assert.Empty(Check("SELECT pay FROM old.Employees", document));
            Assert.Null(new OntologyQueryRule(document, "db").ConfirmedColumns("Employees"));
        }
    }

    private static void AssertRefused(string query) =>
        Assert.Contains(Check(query), issue => issue.Severity == IssueSeverity.Error);
}
