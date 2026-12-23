using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Tables;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// The ontology check against Microsoft's own T-SQL parser (DEC-130), without a server: queries made by mixing the pieces of
/// real ones. In a query the check lets through, every table the parser names, and every column where a real table is in
/// reach, must be confirmed or be a name the query gives. Which table a name means, only a server could say.
/// </summary>
public sealed class SqlServerRuleOracleTests
{
    private const int Queries = 40_000;

    private static readonly SqlServerQueryDialect SqlServer = new();

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static readonly HashSet<string> Confirmed = new(StringComparer.OrdinalIgnoreCase)
    {
        "customers", "invoices", "id", "name", "email", "customer_id", "amount", "issued",
    };

    private static readonly string[] Starts =
    [
        "SELECT name FROM customers",
        "SELECT TOP ( 5 ) c . name , i . amount FROM customers AS c JOIN invoices AS i ON i . customer_id = c . id ORDER BY c . name",
        "WITH t AS ( SELECT 1 AS x ) SELECT x FROM t",
        "SELECT ( SELECT MAX ( q . p ) FROM invoices AS i CROSS APPLY ( SELECT i . amount AS p ) AS q ) AS n FROM customers AS c",
        "SELECT CAST ( amount AS decimal ( 10 , 2 ) ) AS a , DATEADD ( day , 1 , issued ) AS d FROM invoices WITH ( NOLOCK ) WHERE amount > 5",
        "SELECT SUM ( amount ) OVER ( PARTITION BY customer_id ORDER BY issued ) AS s FROM invoices",
        "SELECT name FROM customers WHERE id IN ( SELECT customer_id FROM invoices ) ORDER BY name OFFSET 5 ROWS FETCH NEXT 5 ROWS ONLY",
        "SELECT CASE WHEN id > 1 THEN name ELSE email END AS n FROM customers UNION ALL SELECT name FROM customers",
    ];

    private static readonly string[] Pieces =
    [
        "phone", "\"phone\"", "[phone]", "#no", "\"name\"", "[name]", "date", "limit", "offset", "natural", "using", "window", "payments", "\"payments\"", "[payments]", "#t",
        "customers", "invoices", "c", "i", "t", "q", "x", "name", "id", "amount", "'phone'", "N'x'", "@p1", "$identity", ".", ",", "(", ")", "*", "+", "=", "1", "0x1F",
        "SELECT", "FROM", "JOIN", "LEFT", "CROSS", "APPLY", "ON", "AS", "WHERE", "AND", "NOT", "IN", "IS", "DISTINCT", "UNION", "ALL", "VALUES", "ORDER", "GROUP", "BY", "TOP", "OVER",
        "PARTITION", "COLLATE", "LIKE", "BETWEEN", "EXISTS", "WITH", "MAX", "( SELECT 1 AS phone )", ", payments", ", \"phone\"", ". \"phone\"", ". [phone]", "MAX ( \"phone\" )",
        "ORDER BY \"phone\"", "FROM \"payments\"", "WITH ( INDEX ( 0 ) )", "FOR JSON PATH", "TABLESAMPLE ( 100 PERCENT )", "FOR SYSTEM_TIME ALL", "OPTION ( RECOMPILE )",
        "CROSS APPLY ( SELECT phone AS p ) AS y", "AT TIME ZONE", "IS DISTINCT FROM", "PIVOT ( MAX ( phone ) FOR id IN ( [1] ) ) AS v", "GROUPING SETS ( ( phone ) )",
    ];

    [Fact]
    public void Check_WhateverPasses_NamesOnlyWhatIsConfirmedOrItsOwn()
    {
        var options = new QueryGuardOptions { RowsCapped = true, Rules = [new OntologyQueryRule(Invoices, "invoices")] };
        var parser = new TSql170Parser(initialQuotedIdentifiers: true);
        var random = new Random(20261223);
        var passed = 0;
        var leaks = new List<string>();
        for (var i = 0; i < Queries; i++)
        {
            var query = OntologyRuleOracleTests.Mix(random, Starts, Pieces);
            if (QueryGuard.Check(query, SqlServer, options).Any(issue => issue.Severity == IssueSeverity.Error))
            {
                continue;
            }

            passed++;
            using var reader = new StringReader(query);
            var parsed = parser.Parse(reader, out _);
            var tables = new Tables();
            // Twice: the parser's tree has a query before the CTEs it reads.
            parsed.Accept(tables);
            tables.Real.Clear();
            parsed.Accept(tables);
            var names = new Names(tables);
            parsed.Accept(names);
            if (names.Read.Find(name => !Confirmed.Contains(name) && !names.Given.Contains(name)) is { } leak)
            {
                leaks.Add($"{leak} ← {query}");
            }
        }

        Assert.True(leaks.Count == 0, string.Join(Environment.NewLine, leaks.OrderBy(leak => leak.Length).Take(15)));
        Assert.True(passed > 200, $"Only {passed} queries passed, too few to say anything.");
    }

    // The tables a query reads, the columns it reads where a real table is in reach, and the names it gives itself.
    private sealed class Names(Tables all) : TSqlFragmentVisitor
    {
        private int _reading;

        public List<string> Read { get; } = [];

        public HashSet<string> Given { get; } = new(all.Ctes, StringComparer.OrdinalIgnoreCase);

        public override void ExplicitVisit(QuerySpecification node)
        {
            var tables = new Tables();
            node.FromClause?.Accept(tables);
            var reads = tables.Names.Exists(name => !all.Ctes.Contains(name)) ? 1 : 0;
            _reading += reads;
            base.ExplicitVisit(node);
            _reading -= reads;
        }

        public override void Visit(CommonTableExpression node) => Given.UnionWith(node.Columns.Select(column => column.Value));

        // OFFSET takes no column.
        public override void ExplicitVisit(OffsetClause node)
        {
        }

        // An ORDER BY of a UNION stands outside its SELECTs, and takes the names they give. A column of a subquery or a CTE
        // was checked inside it; one it hasn't got is the server's to refuse.
        public override void Visit(ColumnReferenceExpression node)
        {
            if (_reading > 0 && node.MultiPartIdentifier?.Identifiers is { Count: > 0 } parts
                && (parts.Count == 1 || all.Real.Contains(parts[^2].Value) || !all.Subqueries.Contains(parts[^2].Value)))
            {
                Read.Add(parts[^1].Value);
            }
        }

        public override void Visit(NamedTableReference node) => Read.Add(node.SchemaObject.BaseIdentifier.Value);

        public override void Visit(SelectScalarExpression node)
        {
            if (node.ColumnName?.Value is { } name)
            {
                Given.Add(name);
            }
        }

        public override void Visit(TableReferenceWithAliasAndColumns node) => Given.UnionWith(node.Columns.Select(column => column.Value));
    }

    private sealed class Tables : TSqlFragmentVisitor
    {
        public List<string> Names { get; } = [];

        public HashSet<string> Ctes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public override void Visit(CommonTableExpression node) => Ctes.Add(node.ExpressionName.Value);

        /// <summary>The names real tables go by.</summary>
        public HashSet<string> Real { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The names subqueries and CTEs go by.</summary>
        public HashSet<string> Subqueries { get; } = new(StringComparer.OrdinalIgnoreCase);

        public override void Visit(NamedTableReference node)
        {
            var name = node.SchemaObject.BaseIdentifier.Value;
            Names.Add(name);
            (Ctes.Contains(name) ? Subqueries : Real).Add(node.Alias?.Value ?? name);
        }

        public override void Visit(QueryDerivedTable node) => Subqueries.Add(node.Alias?.Value ?? string.Empty);
    }
}
