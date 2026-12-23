using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace NeuRail.Infrastructure.Tables.Engines;

/// <summary>
/// The ontology's second wall on SQLite (DEC-131). SQLite's authorizer names every table and column a statement reads
/// while SQLite compiles it, so no way of writing a query hides one. A read that isn't confirmed ends the compiling. The
/// few reads SQLite doesn't report are refused by their words (<see cref="Unreported"/>).
/// </summary>
internal static class SqliteReads
{
    private static readonly SqliteQueryDialect Dialect = new();
    private static readonly string[] JoinWords = ["JOIN", "LEFT", "RIGHT", "FULL", "INNER", "CROSS", "OUTER"];

    /// <summary>Compiles a command, without running it, and stops at the first read that isn't confirmed.</summary>
    /// <param name="command">The command, on an open connection.</param>
    /// <param name="rule">The ontology's rule for this database.</param>
    /// <param name="cancellationToken">Ends the check, which looks at every table and view of the database.</param>
    /// <returns>The table and column, or what else the command would do; <see langword="null"/> when all it reads is confirmed.</returns>
    /// <exception cref="SqliteException">SQLite can't compile the command for a reason of its own, such as a syntax error.</exception>
    public static string? FirstUnconfirmed(SqliteCommand command, OntologyQueryRule rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(rule);
        var connection = command.Connection!;

        // Some of what follows looks at the query's words, so SQLite may not read more of them than the dialect does.
        var analysis = Dialect.Analyze(command.CommandText);
        if (analysis.Issues.Any(issue => issue.Code == IssueCodes.QueryUnreadable))
        {
            return "a query NeuRail can't read";
        }

        var confirmed = new Confirmed(rule, Tables(connection));
        var tokens = analysis.Tokens.Where(token => token.Kind != QueryTokenKind.Comment).ToList();
        if (Unreported(tokens, confirmed) is { } unreported)
        {
            return unreported;
        }

        var inside = InsideViews(connection, confirmed, cancellationToken);
        var baseTables = inside.Select(read => read.Table).ToHashSet(StringComparer.OrdinalIgnoreCase);
        baseTables.ExceptWith(tokens.Select(token => token.Value));
        var ctes = Ctes(tokens, onlyLeading: false);
        var leading = Ctes(tokens, onlyLeading: true).Select(Fold).ToHashSet(StringComparer.Ordinal);
        var withoutColumns = new HashSet<string>(StringComparer.Ordinal);
        var picksByText = confirmed.Tables.Exists(each => each.PicksByText && !AllConfirmed(connection, each.Name, confirmed));
        string? refused = null;

        // The authorizer stays only while the command compiles: a full-text table runs queries of its own on its storage
        // when it is read. The compiled command is the one that runs; should SQLite compile it again, its text and the file
        // are the same, and so are its reads.
        raw.sqlite3_set_authorizer(connection.Handle!, (_, action, first, second, database, within) =>
        {
            var problem = action switch
            {
                raw.SQLITE_FUNCTION when picksByText && string.Equals(second, "match", StringComparison.OrdinalIgnoreCase) => "MATCH",
                raw.SQLITE_SELECT or raw.SQLITE_FUNCTION or raw.SQLITE_RECURSIVE => null,
                raw.SQLITE_READ => Problem(first, second, database, within),
                _ => "more than rows",
            };
            refused ??= problem;
            return problem is null ? raw.SQLITE_OK : raw.SQLITE_DENY;
        }, null);
        try
        {
            command.Prepare();
        }
        catch (SqliteException) when (refused is not null)
        {
            return refused;
        }
        finally
        {
            raw.sqlite3_set_authorizer(connection.Handle!, (strdelegate_authorizer?)null, null);
        }

        // A column named "" is told as none.
        return refused ?? withoutColumns.FirstOrDefault(table => HasEmptyName(connection, table));

        string? Problem(string table, string column, string? database, string? within)
        {
            // What a confirmed view reads to be itself. A CTE of the query with that name would be reported alike.
            if (within is not null && !ctes.Contains(within) && inside.Contains((Fold(within), table, column)))
            {
                return null;
            }

            // A table read for none of its columns, as COUNT(*) does. A CTE is reported so too, in no database, and SQLite
            // merges a view into the query, which then reads the view's table, though the query doesn't write its name.
            if (column.Length == 0)
            {
                withoutColumns.Add(table);
                return confirmed.Allows(table) || (string.IsNullOrEmpty(database) && leading.Contains(Fold(table))) || baseTables.Contains(table) ? null : table;
            }

            return database is null or "main" && confirmed.Allows(table, column) ? null : $"{table}.{column}";
        }
    }

    // What the authorizer isn't told: the columns USING and NATURAL compare; the order of an index the query picks; the text a
    // full-text table is called with, table('text'), which is looked for in every column.
    private static string? Unreported(List<QueryToken> tokens, Confirmed confirmed)
    {
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            var (token, next) = (tokens[i], tokens[i + 1]);
            if (token.Is("INDEXED") && next.Is("BY"))
            {
                return "INDEXED BY";
            }

            if (JoinsNaturally(tokens, i) || (next.Text == "(" && (token.Is("USING") || confirmed.IsVirtual(token.Value))))
            {
                return token.Value;
            }
        }

        return null;
    }

    // NATURAL before a join, and not as an alias after AS.
    private static bool JoinsNaturally(List<QueryToken> tokens, int at) =>
        tokens[at].Is("NATURAL") && (at == 0 || !tokens[at - 1].Is("AS")) && Array.Exists(JoinWords, tokens[at + 1].Is);

    private static bool HasEmptyName(SqliteConnection connection, string table)
    {
        using var columns = connection.CreateCommand();
        columns.CommandText = "SELECT 1 FROM pragma_table_xinfo($table) WHERE name = ''";
        columns.Parameters.AddWithValue("$table", table);
        return columns.ExecuteScalar() is not null;
    }

    // Whether every column of a full-text table is confirmed. In FTS3 and FTS4, name MATCH 'phone:5' looks in phone.
    private static bool AllConfirmed(SqliteConnection connection, string table, Confirmed confirmed)
    {
        using var columns = connection.CreateCommand();
        columns.CommandText = "SELECT name FROM pragma_table_info($table)";
        columns.Parameters.AddWithValue("$table", table);
        using var reader = columns.ExecuteReader();
        while (reader.Read())
        {
            if (!confirmed.Allows(table, reader.GetString(0)))
            {
                return false;
            }
        }

        return true;
    }

    // The names a query gives its CTEs: after WITH or a comma, a name, its columns if it lists them, and AS (. Only those of the
    // leading WITH hold in the whole query.
    private static HashSet<string> Ctes(List<QueryToken> tokens, bool onlyLeading)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var depth = 0;
        for (var i = 1; i + 2 < tokens.Count; i++)
        {
            depth += tokens[i - 1].Text switch { "(" => 1, ")" => -1, _ => 0 };
            if (onlyLeading && (!tokens[0].Is("WITH") || (depth == 0 && tokens[i].Is("SELECT"))))
            {
                break;
            }

            if ((depth == 0 || !onlyLeading) && NamesCte(tokens, i))
            {
                names.Add(tokens[i].Value);
            }
        }

        return names;
    }

    private static bool NamesCte(List<QueryToken> tokens, int at)
    {
        var before = tokens[at - 1];
        if (!before.Is("WITH") && !before.Is("RECURSIVE") && before.Text != ",")
        {
            return false;
        }

        var next = tokens[at + 1].Text == "(" ? tokens.FindIndex(at + 1, token => token.Text == ")") + 1 : at + 1;
        if (next == 0 || next + 1 >= tokens.Count || !tokens[next].Is("AS"))
        {
            return false;
        }

        var body = tokens[next + 1];
        return body.Text == "(" || body.Is("NOT") || body.Is("MATERIALIZED");
    }

    // The database's tables and views, and which of them are views or virtual tables.
    private static List<SqliteTable> Tables(SqliteConnection connection)
    {
        var tables = new List<SqliteTable>();
        using var list = connection.CreateCommand();
        list.CommandText = "SELECT name, type = 'view', type = 'table' AND rootpage = 0, sql LIKE '%fts3%' OR sql LIKE '%fts4%' FROM sqlite_schema WHERE type IN ('table', 'view')";
        using var reader = list.ExecuteReader();
        while (reader.Read())
        {
            tables.Add(new SqliteTable(reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(2) && reader.GetBoolean(3)));
        }

        return tables;
    }

    // What each confirmed view reads, found by compiling a read of it: the view, or the CTE inside it, that reads; the
    // table; and the column. Compiling also connects virtual tables, which read their own settings then.
    private static HashSet<(string Within, string Table, string Column)> InsideViews(SqliteConnection connection, Confirmed confirmed, CancellationToken cancellationToken)
    {
        var reads = new HashSet<(string, string, string)>();
        foreach (var (name, isView, _, _) in confirmed.Tables.Where(each => each.IsView || each.IsVirtual))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!confirmed.Allows(name))
            {
                continue;
            }

            var read = $"SELECT * FROM \"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
            Compile(connection, read);
            if (!isView)
            {
                continue;
            }

            raw.sqlite3_set_authorizer(connection.Handle!, (_, action, table, column, _, within) =>
            {
                if (action == raw.SQLITE_READ && within is not null)
                {
                    reads.Add((Fold(within), table, column));
                }

                return raw.SQLITE_OK;
            }, null);
            try
            {
                Compile(connection, read);
            }
            finally
            {
                raw.sqlite3_set_authorizer(connection.Handle!, (strdelegate_authorizer?)null, null);
            }
        }

        return reads;
    }

    // A view SQLite can't compile is left out, so a query on it fails with SQLite's own error.
    private static void Compile(SqliteConnection connection, string query)
    {
        _ = raw.sqlite3_prepare_v2(connection.Handle!, query, out var statement);
        statement?.Dispose();
    }

    // SQLite takes the 26 letters in either case for one name, and no others.
    private static string Fold(string name) => string.Create(name.Length, name, (folded, from) =>
    {
        for (var i = 0; i < folded.Length; i++)
        {
            folded[i] = char.IsAsciiLetterUpper(from[i]) ? char.ToLowerInvariant(from[i]) : from[i];
        }
    });

    // A table or view of the database. PicksByText is an FTS3 or FTS4 table, whose search text can name another column.
    private sealed record SqliteTable(string Name, bool IsView, bool IsVirtual, bool PicksByText);

    // The ontology's answer for this database's own names, each asked once.
    private sealed class Confirmed(OntologyQueryRule rule, List<SqliteTable> tables)
    {
        private readonly Dictionary<string, HashSet<string>?> _columns = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _names = tables.GroupBy(each => each.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(same => same.Key, same => same.Count(), StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _virtual = tables.Where(each => each.IsVirtual).Select(each => each.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        public List<SqliteTable> Tables { get; } = tables;

        public bool IsVirtual(string table) => _virtual.Contains(table);

        public bool Allows(string table) => Columns(table) is not null;

        public bool Allows(string table, string column) => Columns(table)?.Contains(Fold(column)) == true;

        private HashSet<string>? Columns(string table)
        {
            if (!_columns.TryGetValue(table, out var columns))
            {
                // A dot in a table's name would read as a schema. The ontology also takes é and É for one name, SQLite for two.
                var isPlain = !table.Contains('.', StringComparison.Ordinal) && _names.GetValueOrDefault(table) == 1;
                _columns[table] = columns = isPlain ? rule.ConfirmedColumns(table)?.Select(Fold).ToHashSet(StringComparer.Ordinal) : null;
            }

            return columns;
        }
    }
}
