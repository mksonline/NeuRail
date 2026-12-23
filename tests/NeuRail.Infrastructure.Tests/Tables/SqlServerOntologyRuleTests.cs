using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Tables;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// The ontology check over T-SQL's own words and forms (DEC-130). The invoices ontology confirms customers and invoices;
/// <c>phone</c>, <c>date</c> and the like aren't in it, and neither is <c>payments</c>.
/// </summary>
public sealed class SqlServerOntologyRuleTests
{
    private const string OneCte = "WITH c AS (SELECT 1 AS one) ";

    private static readonly SqlServerQueryDialect SqlServer = new();

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static IReadOnlyList<ValidationIssue> Check(string query) =>
        QueryGuard.Check(query, SqlServer, new QueryGuardOptions { RowsCapped = true, Rules = [new OntologyQueryRule(Invoices, "invoices")] });

    [Theory]
    [InlineData("SELECT TOP 10 date FROM customers")]
    [InlineData("SELECT TOP (10) date FROM customers")]
    [InlineData("SELECT TOP 5 PERCENT date FROM customers")]
    [InlineData("SELECT DISTINCT TOP (5) PERCENT WITH TIES date FROM customers ORDER BY name")]
    [InlineData("SELECT limit FROM customers")]
    [InlineData("SELECT TOP 10 limit FROM customers")]
    [InlineData("SELECT offset, name FROM customers")]
    [InlineData("SELECT using FROM customers")]
    [InlineData("SELECT natural FROM customers")]
    [InlineData("SELECT apply FROM customers")]
    [InlineData("SELECT glob FROM customers")]
    [InlineData("SELECT $identity FROM customers")]
    [InlineData("SELECT CHECKSUM(*) FROM customers")]
    [InlineData("SELECT BINARY_CHECKSUM(*) FROM customers")]
    [InlineData("SELECT DISTINCT ((SELECT NULL WHERE 1 = 0) UNION ALL SELECT MAX(payment_id) FROM payments)")]
    [InlineData(OneCte + "SELECT dbo.customers.phone FROM dbo.customers CROSS JOIN c AS dbo")]
    [InlineData(OneCte + "SELECT payment_id FROM c JOIN c AS d ON 1 = 1, payments")]
    [InlineData(OneCte + "SELECT payment_id FROM c limit, payments")]
    [InlineData(OneCte + "SELECT payment_id FROM c CROSS APPLY payments")]
    [InlineData(OneCte + "-- \r, payments AS (SELECT 1 AS payment_id)\n SELECT payment_id FROM payments")]
    [InlineData(OneCte + "/* /* */ , payments AS (SELECT 1 AS payment_id) /* */ */ SELECT payment_id FROM payments")]
    [InlineData("SELECT (SELECT MAX(q.p) FROM customers WITH (INDEX(0)) CROSS APPLY (SELECT phone AS p) AS q) AS name")]
    [InlineData("SELECT (SELECT STRING_AGG(q.p, ',') FROM customers AS c WITH (FORCESEEK(ix(id))) CROSS APPLY (SELECT c.phone AS p) AS q) AS name")]
    [InlineData("WITH CUSTOMERS AS (SELECT 1 AS x) SELECT phone AS name FROM customers")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT TOP 1 c.phone FROM customers AS \uFF43) AS name FROM t AS c")]
    [InlineData("SELECT name AS Phone FROM customers ORDER BY phone")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT customers.phone FROM customers FOR JSON PATH) AS name FROM t AS customers")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT TOP 1 customers.phone FROM customers TABLESAMPLE (100 PERCENT)) AS name FROM t AS customers")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT TOP 1 limit.phone FROM customers limit (NOLOCK)) AS name FROM t AS limit")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT TOP 1 window.phone FROM customers window WHERE 1 = 1) AS name FROM t AS window")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT TOP 1 using.phone FROM customers using WHERE 1 = 1) AS name FROM t AS using")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT (SELECT TOP 1 natural.phone FROM customers natural WHERE 1 = 1) AS name FROM t AS natural")]
    [InlineData("SELECT (SELECT TOP 1 q.p FROM invoices AS i CROSS JOIN (SELECT amount AS p) AS q) AS name FROM customers AS c")]
    [InlineData("SELECT #no AS name FROM customers")]
    [InlineData("SELECT DATEADD(date + 1, 1, issued) AS d FROM invoices")]
    [InlineData("SELECT \"phone\" AS name FROM customers")]
    [InlineData("SELECT customers.\"phone\" AS name FROM customers")]
    [InlineData("SELECT MAX(\"phone\") AS name FROM customers")]
    [InlineData("SELECT name FROM customers ORDER BY \"phone\"")]
    [InlineData("SELECT name FROM customers WHERE \"phone\" = '5'")]
    [InlineData("SELECT payment_id AS name FROM \"payments\"")]
    [InlineData("SELECT (SELECT TOP 1 [tablesample].amount FROM invoices tablesample (100 PERCENT)) AS name FROM customers AS [tablesample]")]
    [InlineData("SELECT name FROM #customers")]
    [InlineData("SELECT name FROM customers WITH (INDEX(ix_phone))")]
    [InlineData("SELECT name FROM customers WITH (NOLOCK, INDEX = 2)")]
    [InlineData("SELECT name FROM customers WITH (2)")]
    [InlineData("SELECT name FROM customers (2)")]
    [InlineData("SELECT name FROM customers AS c (2)")]
    [InlineData("SELECT name FROM customers ()")]
    [InlineData("SELECT name FROM customers AS c WITH (FORCESEEK(ix(customer_id)))")]
    public void Check_UnconfirmedColumnOrTable_IsRefused(string query) =>
        Assert.Contains(Check(query), issue => issue.Severity == IssueSeverity.Error);

    [Theory]
    [InlineData("SELECT TOP 10 name FROM customers ORDER BY name")]
    [InlineData("SELECT TOP (5) PERCENT WITH TIES c.name FROM dbo.customers AS c ORDER BY c.name DESC")]
    [InlineData("SELECT name FROM customers ORDER BY name OFFSET 5 ROWS FETCH NEXT 5 ROWS ONLY")]
    [InlineData("SELECT YEAR(issued) AS y, COUNT(*) AS n, COUNT_BIG(*) AS b FROM invoices GROUP BY YEAR(issued)")]
    [InlineData("SELECT DATEADD(day, 1, issued) AS d, CAST(amount AS decimal(10, 2)) AS a FROM invoices")]
    [InlineData("SELECT c.name, x.n FROM customers c CROSS APPLY (SELECT COUNT(*) AS n FROM invoices i WHERE i.customer_id = c.id) x")]
    [InlineData("SELECT TRIM('x' FROM name) AS n FROM customers WITH (NOLOCK)")]
    [InlineData("SELECT name FROM customers WITH (INDEX = 0, NOLOCK)")]
    [InlineData("SELECT c.name FROM customers AS c WITH (INDEX(0), NOLOCK) JOIN invoices AS i WITH (FORCESEEK) ON i.customer_id = c.id")]
    [InlineData("SELECT \"customers\".\"name\" FROM \"dbo\".\"customers\" ORDER BY \"name\"")]
    [InlineData("SELECT LEFT(name, 3) AS n FROM customers WHERE name NOT LIKE 'a%'")]
    [InlineData("SELECT SUM(amount) OVER (PARTITION BY customer_id ORDER BY issued ROWS UNBOUNDED PRECEDING) AS s FROM invoices")]
    public void Check_OrdinaryQuery_Passes(string query) =>
        Assert.DoesNotContain(Check(query), issue => issue.Severity == IssueSeverity.Error);
}
