using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Tables.Engines;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// The ontology check against SQLite itself (DEC-130): queries made by mixing the pieces of real ones, each compiled with
/// SQLite's authorizer, which names every column a statement reads. Whatever the check lets through may read only
/// confirmed columns. The seed is fixed, so a failure repeats; its query goes to <c>OntologyQueryBypassTests</c>.
/// </summary>
public sealed class OntologyRuleOracleTests
{
    private const int Queries = 200_000;

    private static readonly SqliteQueryDialect Sqlite = new();

    private static readonly OntologyDocument Invoices = OntologySerializer.Read(NeuRail.TestKit.Fixtures.ReadOntology("invoices.ontology.yaml")).Document!;

    private static readonly HashSet<string> Confirmed = new(StringComparer.OrdinalIgnoreCase)
    {
        "customers.id", "customers.name", "customers.email", "invoices.id", "invoices.customer_id", "invoices.amount", "invoices.issued",
    };

    private static readonly string[] Starts =
    [
        "SELECT name FROM customers",
        "SELECT c . name , i . amount FROM customers AS c JOIN invoices AS i ON i . customer_id = c . id",
        "WITH c AS ( SELECT 1 AS one ) SELECT one FROM c",
        "WITH c AS ( SELECT name AS phone FROM customers ) SELECT c . phone FROM c",
        "SELECT d . k FROM ( SELECT name AS k FROM customers ) AS d , customers AS x",
        "SELECT name FROM customers WHERE id IN ( SELECT customer_id FROM invoices ) ORDER BY name LIMIT 5",
        "SELECT sum ( amount ) OVER ( PARTITION BY customer_id ORDER BY issued ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW ) AS s FROM invoices",
        "SELECT CASE WHEN id > 1 THEN name ELSE email END AS n FROM customers UNION ALL SELECT issued FROM invoices",
        "SELECT ( SELECT max ( amount ) FROM invoices AS i WHERE i . customer_id = c . id ) AS m FROM customers AS c",
        "SELECT CAST ( amount AS date ) , name IS NOT DISTINCT FROM email FROM invoices JOIN customers ON customers . id = customer_id",
        "SELECT DISTINCT ( VALUES ( 0 ) UNION SELECT name FROM customers ) AS v",
        "SELECT name FROM customers GROUP BY name HAVING count ( * ) > 1 ORDER BY 1 DESC NULLS LAST",
        "WITH t AS ( SELECT 1 AS x ) SELECT ( SELECT c . x FROM t AS c ) AS name FROM customers AS c",
        "WITH customers AS ( SELECT 1 AS x ) SELECT x FROM customers",
        "SELECT name AS n , 1 AS x FROM customers",
        "WITH s AS ( SELECT 1 AS k ) , t AS ( SELECT s . k AS x FROM s ) SELECT ( SELECT t . x FROM t ) AS n FROM customers",
        "SELECT ( SELECT d . k FROM ( SELECT 1 AS k ) AS d ) AS n FROM customers AS c",
        "SELECT ( SELECT q . p FROM invoices AS i JOIN ( SELECT 1 AS p ) AS q LIMIT 1 ) AS n FROM customers AS c",
        "WITH t ( x ) AS ( VALUES ( 1 ) ) SELECT ( SELECT t . x FROM t ) AS n FROM customers",
        "WITH a AS ( SELECT name FROM customers ) , b AS ( SELECT 1 AS name ) SELECT ( SELECT a . name FROM a ) AS n FROM main . customers AS k",
        "WITH t AS ( SELECT 1 AS x ) SELECT ( SELECT customers . name FROM customers ) AS n FROM t AS customers",
    ];

    private static readonly string[] Pieces =
    [
        "phone", "date", "left", "top", "current", "like", "offset", "payments", "payment_id", "customers", "invoices", "c", "x", "d", "main",
        "name", "id", "amount", "one", "k", "'customers'", "'phone'", "\"phone\"", "[date]", "`phone`", "'payments'", "/* n */", "-- n\n", ".", ",", "(", ")", "*",
        "+", "=", "||", "->", "1", "SELECT", "FROM", "JOIN", "LEFT", "OUTER", "CROSS", "NATURAL", "USING", "ON", "AS", "WHERE", "AND", "NOT", "IN", "IS",
        "DISTINCT", "UNION", "ALL", "VALUES", "ORDER", "GROUP", "BY", "LIMIT", "WINDOW", "OVER", "FILTER", "PARTITION", "ROW", "ROWS", "NULLS", "FIRST",
        "INDEXED", "COLLATE", "NOCASE", "ESCAPE", "LIKE", "BETWEEN", "CASE", "WHEN", "THEN", "END", "EXISTS", "WITH", "count", "max", "trim", "extract",
        "( SELECT 1 AS phone )", ", payments", "( SELECT payment_id FROM payments )", ". phone", "c , payments", "main . customers", "AS customers",
        "NATURAL JOIN c", "JOIN c x", "JOIN customers x ON 1", "NOT INDEXED", "WINDOW payments AS ( ORDER BY 1 )", "UNION ALL SELECT payment_id FROM payments",
        "IS DISTINCT FROM", "OVER ( ORDER BY 1 )", "FROM customers", "FROM payments",
        "C", "CUSTOMERS", "\u00E9", "\u00C9", "AS \u00E9", "AS \u00C9", "\u00E9 . phone", "c . phone", "customers\u00A0", "x\u20ACDISTINCT", "\u00A0", "\uFEFF",
        "?1", "?1FROM", "?FROM", "@p1", "$a(", "$a(()", "rowid", ". rowid", "'c'", "AS 'c'", "MATERIALIZED", "AS MATERIALIZED", "AS NOT MATERIALIZED", "( VALUES ( phone ) )", "VALUES ( phone )", "main . customers AS k",
        "a", "b", "i", "q", "p", "i . amount", "AS i", "AS q", "RIGHT JOIN invoices", "USING ( name )", "USING ( id )", "INDEXED BY ix", "INDEXED BY ix ,", "fetch", "with", "window", "limit", "indexed", "\"limit\"", "AS \"limit\"", "AS indexed", "indexed BY amount", "limit abs ( 1 )", "\"limit\" . amount", "indexed . amount", "t", "s", "AS c", "AS t", "t . phone", "IN payments", "'x' IN payments", "IN ( 1 )",
    ];

    [Fact]
    public void Check_WhateverPasses_ReadsOnlyConfirmedColumns()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var create = connection.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE customers (id, name, email, phone, date, "left", "top", "current", "like", "offset", amount);
                CREATE TABLE invoices (id, customer_id, amount, issued, phone, date, name);
                CREATE INDEX ix ON customers (id);
                CREATE INDEX amount ON invoices (id);
                CREATE TABLE payments (payment_id, name, id);
                """;
            create.ExecuteNonQuery();
        }

        var reads = new List<string>();
        raw.sqlite3_set_authorizer(connection.Handle!, (_, action, table, column, _, _) =>
        {
            if (action == raw.SQLITE_READ)
            {
                reads.Add($"{table}.{column}");
            }

            return raw.SQLITE_OK;
        }, null);
        var options = new QueryGuardOptions { RowsCapped = true, Rules = [new OntologyQueryRule(Invoices, "invoices")] };
        var random = new Random(20261222);
        var passed = 0;
        var leaks = new List<string>();
        for (var i = 0; i < Queries; i++)
        {
            var query = Mix(random, Starts, Pieces);
            reads.Clear();
            var status = raw.sqlite3_prepare_v2(connection.Handle!, query, out var statement);
            statement?.Dispose();
            if (status != raw.SQLITE_OK || QueryGuard.Check(query, Sqlite, options).Any(issue => issue.Severity == IssueSeverity.Error))
            {
                continue;
            }

            passed++;

            // A table read for no column, as COUNT(*) does, comes with an empty one, and so does a CTE.
            var leak = reads.Find(read => read.EndsWith('.') ? read == "payments." : !Confirmed.Contains(read));
            if (leak is not null)
            {
                leaks.Add($"{leak} ← {query.ReplaceLineEndings("\\n")}");
            }
        }

        Assert.True(leaks.Count == 0, string.Join(Environment.NewLine, leaks.OrderBy(leak => leak.Length).Take(15)));
        Assert.True(passed > 1_000, $"Only {passed} queries passed, too few to say anything.");
    }

    /// <summary>
    /// The second wall alone (DEC-131), on every mixed query SQLite compiles, whatever the check says of it: no cell of a
    /// result holds a value of an unconfirmed column, each of which is marked. It must also let through all the check does.
    /// </summary>
    [Fact]
    public void SecondWall_WhateverPasses_ReturnsNoHiddenValueAndRefusesNothingTheCheckAllows()
    {
        const string hidden = "h1dden";
        using var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
        connection.Open();
        using (var create = connection.CreateCommand())
        {
            create.CommandText = $"""
                CREATE TABLE customers (id, name, email, phone, date, "left", "top", "current", "like", "offset", amount);
                CREATE TABLE invoices (id, customer_id, amount, issued, phone, date, name);
                CREATE INDEX ix ON customers (id);
                CREATE INDEX amount ON invoices (id);
                CREATE TABLE payments (payment_id, name, id);
                INSERT INTO customers VALUES (1, 'Ana', 'a', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}'), (2, 'Bo', 'b', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}', '{hidden}');
                INSERT INTO invoices VALUES (1, 1, 5, '2026-01-01', '{hidden}', '{hidden}', '{hidden}'), (2, 2, 6, '2026-01-02', '{hidden}', '{hidden}', '{hidden}');
                INSERT INTO payments VALUES ('{hidden}', '{hidden}', '{hidden}');
                """;
            create.ExecuteNonQuery();
        }

        var rule = new OntologyQueryRule(Invoices, "invoices");
        var options = new QueryGuardOptions { RowsCapped = true, Rules = [rule] };
        var random = new Random(20261224);
        var (passed, caught) = (0, 0);
        var wrong = new List<string>();
        for (var i = 0; i < Queries; i++)
        {
            var query = Mix(random, Starts, Pieces);
            if (raw.sqlite3_prepare_v2(connection.Handle!, query, out var statement) != raw.SQLITE_OK)
            {
                continue;
            }

            statement.Dispose();
            using var command = connection.CreateCommand();
            command.CommandText = query;
            if (SqliteReads.FirstUnconfirmed(command, rule, TestContext.Current.CancellationToken) is { } refused)
            {
                caught++;
                if (!QueryGuard.Check(query, Sqlite, options).Any(issue => issue.Severity == IssueSeverity.Error))
                {
                    wrong.Add($"refuses {refused} ← {query.ReplaceLineEndings("\\n")}");
                }

                continue;
            }

            passed++;
            _ = raw.sqlite3_prepare_v2(connection.Handle!, query, out var run);
            using (run)
            {
                for (var row = 0; row < 20 && raw.sqlite3_step(run) == raw.SQLITE_ROW; row++)
                {
                    if (Enumerable.Range(0, raw.sqlite3_column_count(run)).Any(column => raw.sqlite3_column_text(run, column).utf8_to_string()?.Contains(hidden, StringComparison.OrdinalIgnoreCase) == true))
                    {
                        wrong.Add($"returns a hidden value ← {query.ReplaceLineEndings("\\n")}");
                        break;
                    }
                }
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count}:{Environment.NewLine}{string.Join(Environment.NewLine, wrong.OrderBy(each => each.Length).Take(15))}");
        Assert.True(passed > 1_000 && caught > 200, $"{passed} queries passed and {caught} were refused, too few to say anything.");
    }

    /// <summary>A real query with one to four pieces added, swapped or dropped.</summary>
    internal static string Mix(Random random, string[] starts, string[] pieces)
    {
        var tokens = starts[random.Next(starts.Length)].Split(' ').ToList();
        for (var changes = random.Next(1, 5); changes > 0; changes--)
        {
            var at = random.Next(1, tokens.Count + 1);
            var piece = pieces[random.Next(pieces.Length)];
            switch (random.Next(5))
            {
                case 0 when at < tokens.Count:
                    tokens.RemoveAt(at);
                    break;
                case 1 or 2 when at < tokens.Count:
                    tokens[at] = piece;
                    break;
                default:
                    tokens.Insert(at, piece);
                    break;
            }
        }

        return string.Join(' ', tokens);
    }
}
