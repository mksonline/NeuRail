using NeuRail.Core.Ontology;
using NeuRail.Infrastructure.Tables.Engines;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// The ontology's second wall on SQL Server (DEC-131): what Microsoft's parser says a query reads, each name looked for
/// where the server looks for it. No server is asked.
/// </summary>
public sealed class SqlServerReadsTests
{
    private const string OneCte = "WITH t AS (SELECT 1 AS one, 2 AS phone) ";

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static string? FirstUnconfirmed(string query) => SqlServerReads.FirstUnconfirmed(query, new OntologyQueryRule(Invoices, "invoices"));

    [Theory]
    [InlineData("SELECT phone FROM customers", "phone")]
    [InlineData("SELECT \"phone\" FROM customers", "phone")]
    [InlineData("SELECT c.[phone] FROM customers AS c", "c.phone")]
    [InlineData("SELECT dbo.customers.phone FROM dbo.customers", "dbo.customers.phone")]
    [InlineData("SELECT name FROM customers WHERE phone = '1'", "phone")]
    [InlineData("SELECT name FROM customers ORDER BY phone", "phone")]
    [InlineData("SELECT name AS phone FROM customers ORDER BY phone + ''", "phone")]
    [InlineData("SELECT name AS Phone FROM customers ORDER BY phone", "phone")]
    [InlineData("SELECT COUNT(*) FROM customers GROUP BY phone", "phone")]
    [InlineData("SELECT SUM(amount) OVER (PARTITION BY phone) AS s FROM invoices", "phone")]
    [InlineData("SELECT * FROM customers", "*")]
    [InlineData("SELECT c.* FROM customers c", "*")]
    [InlineData("SELECT CHECKSUM(*) FROM customers", "*")]
    [InlineData("SELECT $identity FROM customers", "PseudoColumnIdentity")]
    [InlineData("SELECT id FROM payments", "payments")]
    [InlineData("SELECT COUNT(*) FROM customers, payments", "payments")]
    [InlineData("SELECT name FROM customers WHERE id IN (SELECT id FROM payments)", "payments")]
    [InlineData("SELECT name.value('.', 'int') AS n FROM customers", "name.value")]
    [InlineData("SELECT dbo.secrets(id) AS n FROM customers", "dbo.secrets")]
    [InlineData("SELECT v.[1] FROM customers PIVOT (MAX(phone) FOR id IN ([1])) AS v", "PIVOT")]
    [InlineData("SELECT p.[1] FROM (SELECT phone, amount FROM invoices) AS s PIVOT (SUM(amount) FOR phone IN ([1])) AS p", "phone")]
    [InlineData("SELECT u.v FROM customers UNPIVOT (v FOR k IN (name, phone)) AS u", "PIVOT")]
    [InlineData("SELECT value FROM OPENJSON('[1]')", "OpenJsonTableReference")]
    [InlineData("SELECT DATEADD(day, 1, phone) FROM customers", "phone")]
    [InlineData("SELECT LEN(phone) FROM customers", "phone")]
    [InlineData("SELECT DATEPART(phone + 1, issued) FROM invoices", "phone")]
    // A derived table's or CTE's own name for a column doesn't open a real table's.
    [InlineData(OneCte + "SELECT phone FROM customers", "phone")]
    [InlineData(OneCte + "SELECT (SELECT phone FROM customers) AS n FROM t", "phone")]
    [InlineData(OneCte + "SELECT (SELECT customers.phone FROM customers FOR JSON PATH) AS n FROM t AS customers", "customers.phone")]
    [InlineData("WITH Customers AS (SELECT 1 AS phone) SELECT phone FROM customers", "phone")]
    [InlineData("WITH a AS (SELECT id FROM payments), payments AS (SELECT 1 AS id) SELECT id FROM a", "payments")]
    [InlineData(OneCte + "SELECT one FROM dbo.t", "dbo.t")]
    // ON sees only the tables of its own join; the rest is looked for further out.
    [InlineData("SELECT (SELECT TOP 1 i.amount FROM (SELECT 1 AS phone) AS c, invoices AS i JOIN invoices AS j ON c.phone = 1) AS n FROM customers AS c", "c.phone")]
    [InlineData("SELECT x.p FROM customers AS c CROSS APPLY (SELECT c.phone AS p) AS x", "c.phone")]
    [InlineData("SELECT name FROM customers UNION ALL SELECT phone FROM customers", "phone")]
    [InlineData("SELECT name FROM customers UNION ALL SELECT name FROM customers ORDER BY phone", "phone")]
    [InlineData("SELECT v.a FROM customers c CROSS APPLY (VALUES (c.phone)) AS v(a)", "c.phone")]
    [InlineData("SELECT c.name FROM customers", "c.name")]
    // An index gives its rows in its own order, which tells of a column nobody confirmed.
    [InlineData("SELECT name FROM customers WITH (INDEX(ix_phone))", "INDEX")]
    [InlineData("SELECT name FROM customers WITH (INDEX = 2)", "INDEX")]
    [InlineData("SELECT name FROM customers WITH (NOLOCK, FORCESEEK(ix(id)))", "FORCESEEK")]
    [InlineData("SELECT name FROM customers OPTION (USE PLAN N'<x/>')", "UsePlan")]
    [InlineData("SELECT name FROM customers FOR BROWSE", "BrowseForClause")]
    // Functions that tell of other tables, the server or the login.
    [InlineData("SELECT IDENT_CURRENT('payments') AS n", "IDENT_CURRENT")]
    [InlineData("SELECT OBJECTPROPERTYEX(OBJECT_ID('payments'), 'Cardinality') AS n", "OBJECTPROPERTYEX")]
    [InlineData("SELECT SUSER_SNAME() AS n", "SUSER_SNAME")]
    [InlineData("SELECT SYSTEM_USER AS n", "SystemUser")]
    [InlineData("SELECT CURRENT_USER AS n", "CurrentUser")]
    [InlineData("WITH c AS (SELECT name FROM customers) SELECT name FROM c WITH (INDEX(2))", "INDEX")]
    [InlineData("SELECT p.[1] FROM (SELECT id, amount FROM invoices) AS s PIVOT (dbo.agg(amount) FOR id IN ([1])) AS p", "dbo.agg")]
    [InlineData("SELECT phone FROM (SELECT name AS phone, email FROM customers) AS s UNPIVOT (v FOR k IN (phone, email)) AS u, customers AS c", "phone")]
    [InlineData("SELECT TOP (SELECT MAX(id) FROM payments) name FROM customers", "payments")]
    public void FirstUnconfirmed_ReadsMoreThanTheOntologyConfirms_NamesIt(string query, string expected) => Assert.Equal(expected, FirstUnconfirmed(query));

    [Theory]
    [InlineData("SELECT TOP (5) PERCENT WITH TIES c.name FROM dbo.customers AS c ORDER BY c.name DESC")]
    [InlineData("SELECT [name], \"email\" FROM [dbo].[customers]")]
    [InlineData("SELECT DISTINCT [name] FROM [customers] WHERE [name] IS NOT NULL")]
    [InlineData("SELECT name FROM customers ORDER BY name OFFSET 5 ROWS FETCH NEXT 5 ROWS ONLY")]
    [InlineData("SELECT YEAR(issued) AS y, COUNT(*) AS n, COUNT_BIG(*) AS b FROM invoices GROUP BY YEAR(issued) ORDER BY n")]
    [InlineData("SELECT DATEADD(day, 1, issued) AS d, CAST(amount AS decimal(10, 2)) AS a, CONVERT(varchar(10), issued, 120) AS c FROM invoices")]
    [InlineData("SELECT c.name, x.n FROM customers c CROSS APPLY (SELECT COUNT(*) AS n FROM invoices i WHERE i.customer_id = c.id) x WHERE n > 1")]
    [InlineData("SELECT TRIM('x' FROM name) AS n FROM customers WITH (NOLOCK)")]
    [InlineData("SELECT c.name FROM customers AS c WITH (INDEX(0), NOLOCK) JOIN invoices AS i WITH (FORCESEEK) ON i.customer_id = c.id")]
    [InlineData("SELECT SUM(amount) OVER (PARTITION BY customer_id ORDER BY issued ROWS UNBOUNDED PRECEDING) AS s FROM invoices")]
    [InlineData("SELECT STRING_AGG(name, ',') WITHIN GROUP (ORDER BY name) AS n FROM customers")]
    [InlineData("SELECT CASE WHEN id > 1 THEN name ELSE email END AS n FROM customers UNION ALL SELECT name FROM customers ORDER BY n")]
    [InlineData("WITH n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n WHERE x < 10) SELECT x FROM n")]
    [InlineData("WITH a AS (SELECT name AS n FROM customers), b AS (SELECT n FROM a) SELECT b.n, B.N AS m FROM b")]
    [InlineData("SELECT v.a FROM (VALUES (1), (2)) AS v(a)")]
    [InlineData("SELECT name COLLATE Latin1_General_BIN AS n FROM customers OPTION (RECOMPILE)")]
    [InlineData("SELECT name FROM customers WHERE EXISTS (SELECT 1 FROM invoices WHERE customer_id = customers.id AND amount > @p1)")]
    [InlineData("SELECT @p1 AS value")]
    [InlineData("SELECT nowhere")]
    [InlineData("SELECT CURRENT_TIMESTAMP AS n")]
    [InlineData("SELECT JSON_OBJECT('n': name NULL ON NULL) AS j, JSON_ARRAY(name ABSENT ON NULL) AS a FROM customers FOR JSON PATH")]
    [InlineData("SELECT ISNULL(name, '') AS a, LEN(name) AS b, CONCAT(name, email) AS c, ROUND(id, 0) AS d, GETDATE() AS e, HASHBYTES('SHA2_256', name) AS f, ROW_NUMBER() OVER (ORDER BY id) AS g, STDEV(id) OVER () AS h FROM customers")]
    [InlineData("SELECT p.customer_id, [2025], p.[2026] FROM (SELECT customer_id, amount, YEAR(issued) AS y FROM invoices) AS s PIVOT (SUM(amount) FOR y IN ([2025], [2026])) AS p ORDER BY [2025]")]
    [InlineData("SELECT u.k, u.v FROM (SELECT name, email FROM customers) AS s UNPIVOT (v FOR k IN (name, email)) AS u")]
    [InlineData("SELECT CAST(name AS nameType) AS n, SUM(id) OVER w AS s FROM customers WINDOW w AS (PARTITION BY name)")]
    [InlineData("WITH t AS (SELECT 1 AS total) SELECT Total FROM t")]
    public void FirstUnconfirmed_OnlyConfirmedReads_IsNull(string query) => Assert.Null(FirstUnconfirmed(query));

    [Fact]
    public void FirstUnconfirmed_WhatItCantParse_IsRefused() => Assert.NotNull(FirstUnconfirmed("SELECT name FROM"));
}
