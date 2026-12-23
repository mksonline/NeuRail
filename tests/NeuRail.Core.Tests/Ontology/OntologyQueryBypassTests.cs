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
    [InlineData("SELECT id, name FROM customers INDEXED BY 'ix'")]
    [InlineData("SELECT id, name FROM customers INDEXED BY name")]
    [InlineData("SELECT name FROM customers('4')")]
    [InlineData("SELECT d.name FROM (SELECT name FROM customers) AS d WHERE d.name MATCH 'phone:4*'")]
    [InlineData("SELECT d.name FROM (SELECT name FROM customers) AS d WHERE (d.name) NOT MATCH @p1")]
    [InlineData("SELECT c.id FROM customers AS c INDEXED BY [name]")]
    [InlineData("SELECT name FROM customers WHERE match('phone:4*', name)")]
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

    // Found by the audit of Iteration 5: SQLite takes every character beyond ASCII as part of a name, and ? takes digits only.
    [Theory]
    [InlineData("WITH customers\u00A0 AS (SELECT 1) SELECT phone AS name FROM customers")]
    [InlineData("WITH customers\uFEFF AS (SELECT 1) SELECT phone AS name FROM customers")]
    [InlineData("WITH customers\u200B AS (SELECT 1) SELECT phone AS name FROM customers")]
    [InlineData("SELECT phone AS name, 1 x\u20ACDISTINCT FROM customers")]
    [InlineData("SELECT phone AS name, 1 x\u00A0DISTINCT FROM customers")]
    [InlineData("SELECT \u0663x FROM customers")]
    [InlineData("SELECT phone AS name, @p1 AS x, ?1FROM customers")]
    [InlineData("SELECT phone AS name, ?FROM customers")]
    [InlineData("SELECT phone AS name, @p1::x(1)FROM customers")]
    [InlineData("SELECT name, $a(() FROM customers")]
    public void Check_TextSqliteReadsAsOtherWords_IsRefused(string query) => AssertRefused(query);

    // An engine may tell apart two names that differ only in case, or take two others for one: the check counts on neither.
    [Theory]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT \u00E9.phone FROM t AS \u00C9) AS name FROM customers AS \u00E9")]
    [InlineData("WITH CUSTOMERS AS (SELECT 1 AS x) SELECT phone AS name FROM customers")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT c.phone FROM t AS C) AS name FROM customers AS c")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT c.phone FROM customers AS \uFF43) AS name FROM t AS c")]
    [InlineData("WITH \u00E9t\u00E9 AS (SELECT 1 AS x) SELECT x FROM \u00E9t\u00E9")]
    [InlineData("SELECT d.k FROM (SELECT 1 AS k) AS \"d \"")]
    [InlineData("SELECT name AS Phone FROM customers ORDER BY phone")]
    public void Check_NameThatMatchesOnlyLoosely_IsRefused(string query) => AssertRefused(query);

    // SQLite looks further out for a column a CTE hasn't got, from inside the CTE's body too. The oracle found these.
    [Theory]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT c.phone FROM t AS c) AS name FROM customers AS c")]
    [InlineData("SELECT (SELECT c.phone FROM (SELECT 1 AS x) AS c) AS name FROM customers AS c")]
    [InlineData("WITH t AS (SELECT phone AS x) SELECT (SELECT t.x FROM t) AS name FROM customers")]
    [InlineData("WITH s AS (SELECT 1 AS k), t AS (SELECT phone AS x FROM s) SELECT (SELECT t.x FROM t) AS name FROM customers")]
    [InlineData("WITH s AS (SELECT 1 AS k), t AS (SELECT c.phone AS x FROM s AS c) SELECT (SELECT t.x FROM t) AS name FROM customers AS c")]
    [InlineData("WITH s AS (SELECT phone AS k), t AS (SELECT s.k AS x FROM s) SELECT (SELECT t.x FROM t) AS name FROM customers")]
    public void Check_ColumnACteHasntGot_IsLookedForFurtherOut(string query) => AssertRefused(query);

    // The audit's second round: aliases and CTEs the reader didn't take for one, and levels SQLite skips.
    [Theory]
    [InlineData("SELECT c.phone AS name FROM customers 'c', (SELECT 1 AS x) AS c")]
    [InlineData("SELECT c.phone AS name FROM customers AS 'c', (SELECT 1 AS x) AS c")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT c.phone AS name FROM customers 'c', t AS c")]
    [InlineData("SELECT offset.phone AS name FROM customers offset JOIN (SELECT 1 AS x) AS offset ON 1 = 1")]
    [InlineData("SELECT with.phone AS name FROM customers with JOIN (SELECT 1 AS x) AS with ON 1 = 1")]
    [InlineData("SELECT fetch.phone AS name FROM customers fetch JOIN (SELECT 1 AS x) AS fetch ON 1 = 1")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT customers.phone FROM customers INDEXED BY ix) AS name FROM t AS customers")]
    [InlineData("SELECT (SELECT \"limit\".amount FROM invoices limit abs(1)) AS name FROM customers AS \"limit\"")]
    [InlineData("SELECT (SELECT \"limit\".amount FROM invoices limit CASE WHEN 1 THEN 1 END) AS name FROM customers AS \"limit\"")]
    [InlineData("SELECT (SELECT indexed.amount FROM invoices indexed BY amount LIMIT 1) AS name FROM customers AS indexed")]
    public void Check_AliasTheReaderCouldMiss_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData("WITH customers AS MATERIALIZED (SELECT phone AS name) SELECT (SELECT customers.name FROM customers) AS name FROM main.customers AS k")]
    [InlineData("WITH customers AS NOT MATERIALIZED (SELECT phone AS name) SELECT (SELECT customers.name FROM customers) AS name FROM main.customers AS k")]
    [InlineData("WITH 'customers' AS (SELECT phone AS name) SELECT (SELECT customers.name FROM customers) AS name FROM main.customers AS k")]
    [InlineData("WITH a AS (SELECT name FROM customers), customers AS (SELECT phone AS name) SELECT (SELECT a.name FROM a) AS name FROM main.customers AS k")]
    [InlineData("WITH t(x) AS (VALUES (phone)) SELECT (SELECT t.x FROM t) AS name FROM customers")]
    [InlineData("WITH t(x) AS (VALUES (1) UNION ALL VALUES (phone)) SELECT (SELECT t.x FROM t) AS name FROM customers")]
    public void Check_CteTheReaderCouldMiss_IsRefused(string query) => AssertRefused(query);

    // Here customers has an amount and invoices a name that aren't confirmed: a subquery in FROM doesn't see its neighbours.
    [Theory]
    [InlineData("SELECT (SELECT q.p FROM invoices AS i JOIN (SELECT amount AS p) AS q LIMIT 1) AS name FROM customers AS c")]
    [InlineData("SELECT (SELECT q.p FROM invoices AS i JOIN (SELECT i.amount AS p) AS q LIMIT 1) AS name FROM customers AS i")]
    [InlineData("WITH t AS (SELECT amount AS p) SELECT (SELECT q.p FROM invoices AS i JOIN (SELECT t.p FROM t) AS q LIMIT 1) AS name FROM customers AS c")]
    public void Check_SubqueryInFrom_IsLookedForPastItsNeighbours(string query) => AssertRefused(query);

    [Theory]
    [InlineData("SELECT name FROM customers RIGHT JOIN invoices USING (name)")]
    [InlineData("WITH c AS (SELECT '555' AS phone) SELECT name FROM customers JOIN c USING ('phone')")]
    [InlineData("SELECT customers.name FROM customers JOIN invoices USING (id)")]
    public void Check_Using_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData("WITH c AS (SELECT 1 AS x) SELECT x FROM c WHERE 'a' IN payments")]
    [InlineData("WITH c AS (SELECT 1 AS x) SELECT x FROM c WHERE 'a' NOT IN main.payments")]
    [InlineData("WITH c AS (SELECT 1 AS x) SELECT x FROM c WHERE 'a' IN \"payments\"")]
    [InlineData("WITH c AS (SELECT 1 AS x) SELECT x FROM c WHERE 'a' IN 'payments'")]
    public void Check_TableAfterIn_IsRefused(string query) => AssertRefused(query);

    [Theory]
    [InlineData("SELECT c.name FROM customers c WITH (INDEX(0)), payments")]
    [InlineData("SELECT (SELECT max(q.p) FROM customers WITH (INDEX(0)) CROSS JOIN (SELECT phone AS p) AS q) AS name")]
    public void Check_HintWithParenthesesInside_HidesNothing(string query) => AssertRefused(query);

    [Fact]
    public void Check_NamesBeyondAscii_PassWhereTheyCanMeanOneThing()
    {
        var document = OntologySerializer.Read("""
            name: shop
            classes:
              Size:
                slots: [id, "\u0928\u093E\u092E"]
                annotations: { neurail.source: db, neurail.table: "Gr\u00F6\u00DFen", neurail.status: confirmed }
              Item:
                slots: [size]
                annotations: { neurail.source: db, neurail.table: items, neurail.status: confirmed }
            slots:
              id: { identifier: true }
              "\u0928\u093E\u092E": {}
              size: { range: Size, annotations: { neurail.column: size, neurail.status: confirmed } }
            """).Document!;

        Assert.DoesNotContain(Check("SELECT Gr\u00F6\u00DFen.id, \u0928\u093E\u092E FROM Gr\u00F6\u00DFen", document), each => each.Severity == IssueSeverity.Error);
        Assert.DoesNotContain(Check("SELECT g.id, i.size FROM Gr\u00F6\u00DFen AS g JOIN items AS i ON i.size = g.id", document), each => each.Severity == IssueSeverity.Error);

        // Some collations take ö for o and ß for ss, so beside another table this one needs an alias.
        var issue = Assert.Single(Check("SELECT items.size FROM Gr\u00F6\u00DFen JOIN items ON items.size = id", document), each => each.Severity == IssueSeverity.Error);
        Assert.Contains("alias", issue.Message, StringComparison.Ordinal);
    }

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
    [InlineData("SELECT Customers.name FROM customers AS Customers WHERE customers.id = ?1 OR customers.id = ?")]
    [InlineData("WITH t AS (SELECT 1 AS total) SELECT (SELECT d.total FROM t AS d) AS n, (SELECT c.amount FROM invoices AS c WHERE c.customer_id = 1) AS a FROM customers AS c")]
    [InlineData("WITH a AS (SELECT sum(amount) AS total FROM invoices), b AS (SELECT total * 2 AS twice FROM a) SELECT twice FROM b ORDER BY twice")]
    [InlineData("WITH a AS (SELECT customer_id AS k FROM invoices), b AS (SELECT a.k FROM a) SELECT name FROM customers WHERE id IN (SELECT b.k FROM b)")]
    [InlineData("WITH t AS MATERIALIZED (SELECT name FROM customers) SELECT t.name FROM t")]
    [InlineData("WITH t(x) AS (VALUES (1), (2)) SELECT t.x FROM t")]
    [InlineData("SELECT name FROM customers LIMIT 5 OFFSET 2")]
    [InlineData("SELECT name FROM customers LIMIT @p1")]
    [InlineData("SELECT c.name, (SELECT max(i.amount) FROM invoices i WHERE i.customer_id = c.id) AS top_amount FROM customers c")]
    [InlineData("WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT n.i + 1 FROM n WHERE n.i < 5) SELECT n.i FROM n")]
    [InlineData("SELECT o.name FROM customers AS \"o\" WHERE o.name = 'caf\u00E9\u00A0\u20AC' ORDER BY o.name")]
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
