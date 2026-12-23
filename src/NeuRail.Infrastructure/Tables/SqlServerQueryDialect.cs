using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// QueryGuard's SQL Server dialect (C1, DEC-075): a real T-SQL parse with Microsoft's ScriptDom, in place of M11's word
/// check. Statements are classed by their parsed type, so <c>SELECT … INTO</c> is a write and <c>EXEC(@sql)</c> runs
/// code; inside a read, the system catalog (<c>sys.*</c>, the old <c>sys…</c> views, <c>@@</c> values) is refused while
/// <c>INFORMATION_SCHEMA</c> is allowed (owner decision 5), and <c>OPENROWSET</c>, other databases and servers,
/// <c>fn_</c> system functions and <c>NEXT VALUE FOR</c> are refused. Server side only, so the browser download doesn't
/// grow; the editor gets these diagnostics from Check.
/// </summary>
public sealed class SqlServerQueryDialect : IQueryDialect
{
    /// <summary>The dialect's id, the database credential's engine.</summary>
    public const string DialectId = "sqlserver";

    // SQL Server's old catalog views, which resolve without the sys schema.
    private static readonly HashSet<string> CompatibilityViews = new(StringComparer.OrdinalIgnoreCase)
    {
        "sysobjects", "syscolumns", "sysindexes", "sysindexkeys", "sysusers", "sysdatabases", "syslogins", "sysprocesses", "sysservers",
        "syscomments", "sysfiles", "sysfilegroups", "systypes", "sysxlogins", "sysmessages", "sysconfigures", "syslanguages",
        "syscacheobjects", "sysperfinfo", "sysaltfiles", "sysdevices", "sysremotelogins", "sysoledbusers", "syslockinfo",
        "sysforeignkeys", "sysconstraints", "sysreferences", "sysdepends", "syspermissions", "sysprotects", "sysmembers",
        "sysfulltextcatalogs", "syscharsets", "syscurconfigs", "sysopentapes",
    };

    /// <inheritdoc />
    public string Id => DialectId;

    /// <inheritdoc />
    public QueryAnalysis Analyze(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var parser = new TSql170Parser(initialQuotedIdentifiers: true);
        using var reader = new StringReader(query);
        var fragment = parser.Parse(reader, out var errors);
        var tokens = Tokens(fragment?.ScriptTokenStream ?? (IList<TSqlParserToken>)[]);
        if (errors.Count > 0 || fragment is not TSqlScript script)
        {
            var error = errors.FirstOrDefault();
            return new QueryAnalysis
            {
                Tokens = tokens,
                Statements = [],
                Issues = [ValidationIssue.Error(
                    IssueCodes.QueryUnreadable,
                    error is null ? "SQL Server can't read the query." : $"SQL Server can't read the query at line {error.Line}, column {error.Column}: {error.Message}",
                    "Fix the query, then run again.")],
            };
        }

        // Whether a lone \r ends a -- comment is for the server to say, so the check never has to guess what it reads.
        if (tokens.Exists(token => token.Kind == QueryTokenKind.Comment && token.Text.StartsWith("--", StringComparison.Ordinal)
            && token.Start + token.Text.Length < query.Length && query[token.Start + token.Text.Length] == '\r'
            && (token.Start + token.Text.Length + 1 == query.Length || query[token.Start + token.Text.Length + 1] != '\n')))
        {
            return new QueryAnalysis
            {
                Tokens = tokens,
                Statements = [],
                Issues = [ValidationIssue.Error(
                    IssueCodes.QueryUnreadable, "A -- comment ends with a lone carriage return, which databases read differently.", "End the line with a line feed, then run again.")],
            };
        }

        var statements = script.Batches.SelectMany(batch => batch.Statements).Select(Classify).ToList();
        var inside = new Inside();
        foreach (var statement in script.Batches.SelectMany(batch => batch.Statements).Where(statement => statement is SelectStatement { Into: null }))
        {
            statement.Accept(inside);
        }

        return new QueryAnalysis { Tokens = tokens, Statements = statements, Issues = [.. inside.Issues.DistinctBy(issue => issue.Message)] };
    }

    private static QueryStatement Classify(TSqlStatement statement)
    {
        var start = statement.StartOffset;
        var keyword = statement.ScriptTokenStream is { } stream && statement.FirstTokenIndex >= 0 && statement.FirstTokenIndex < stream.Count
            ? stream[statement.FirstTokenIndex].Text.ToUpperInvariant()
            : statement.GetType().Name;
        var kind = statement switch
        {
            SelectStatement { Into: not null } => QueryStatementKind.Write,
            SelectStatement => QueryStatementKind.Read,
            InsertStatement or UpdateStatement or DeleteStatement or MergeStatement or BulkInsertStatement or InsertBulkStatement => QueryStatementKind.Write,
            ExecuteStatement or ExecuteAsStatement => QueryStatementKind.Code,
            TransactionStatement => QueryStatementKind.Transaction,
            DeclareVariableStatement or DeclareTableVariableStatement or DeclareCursorStatement or SetVariableStatement or PredicateSetStatement
                or SetOnOffStatement or UseStatement or SetCommandStatement => QueryStatementKind.Setting,
            TruncateTableStatement => QueryStatementKind.Schema,
            _ when statement.GetType().Name.StartsWith("Create", StringComparison.Ordinal) || statement.GetType().Name.StartsWith("Alter", StringComparison.Ordinal)
                || statement.GetType().Name.StartsWith("Drop", StringComparison.Ordinal) => QueryStatementKind.Schema,
            _ => QueryStatementKind.Other,
        };
        if (kind == QueryStatementKind.Write && statement is SelectStatement)
        {
            keyword = "SELECT … INTO";
        }

        return new QueryStatement(kind, keyword, start);
    }

    private static List<QueryToken> Tokens(IList<TSqlParserToken> stream)
    {
        var tokens = new List<QueryToken>(stream.Count);
        foreach (var token in stream)
        {
            var text = token.Text ?? string.Empty;
            QueryToken? read = token.TokenType switch
            {
                TSqlTokenType.WhiteSpace or TSqlTokenType.EndOfFile => null,
                TSqlTokenType.SingleLineComment => new QueryToken(QueryTokenKind.Comment, text, token.Offset, text.Length >= 2 ? text[2..] : string.Empty),
                TSqlTokenType.MultilineComment => new QueryToken(QueryTokenKind.Comment, text, token.Offset, text.Length >= 4 ? text[2..^2] : string.Empty),
                TSqlTokenType.AsciiStringLiteral or TSqlTokenType.UnicodeStringLiteral => new QueryToken(QueryTokenKind.Text, text, token.Offset, Unquote(text)),
                TSqlTokenType.Integer or TSqlTokenType.Numeric or TSqlTokenType.Real or TSqlTokenType.Money or TSqlTokenType.HexLiteral =>
                    new QueryToken(QueryTokenKind.Number, text, token.Offset, text),
                TSqlTokenType.Variable => new QueryToken(QueryTokenKind.Parameter, text, token.Offset, text),
                // [name] and "name": with QUOTED_IDENTIFIER on, as the client connects, double quotes hold a name.
                TSqlTokenType.QuotedIdentifier or TSqlTokenType.AsciiStringOrQuotedIdentifier => new QueryToken(QueryTokenKind.QuotedName, text, token.Offset, UnquoteName(text)),
                TSqlTokenType.LeftParenthesis or TSqlTokenType.RightParenthesis or TSqlTokenType.Comma or TSqlTokenType.Dot or TSqlTokenType.Semicolon =>
                    new QueryToken(QueryTokenKind.Punctuation, text, token.Offset, text),
                TSqlTokenType.Identifier => new QueryToken(QueryTokenKind.Word, text, token.Offset, text),
                _ when text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') => new QueryToken(QueryTokenKind.Word, text, token.Offset, text),
                _ => new QueryToken(QueryTokenKind.Operator, text, token.Offset, text),
            };
            if (read is not null)
            {
                tokens.Add(read);
            }
        }

        return tokens;
    }

    private static string UnquoteName(string text) =>
        text.Length < 2 ? text
            : text[0] == '[' ? text[1..^1].Replace("]]", "]", StringComparison.Ordinal)
            : text[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);

    private static string Unquote(string literal)
    {
        var start = literal.StartsWith('N') || literal.StartsWith('n') ? 2 : 1;
        return literal.Length > start ? literal[start..^1].Replace("''", "'", StringComparison.Ordinal) : string.Empty;
    }

    private static ValidationIssue Catalog(string what) =>
        ValidationIssue.Error(IssueCodes.QuerySystemCatalog, $"The query reads the system catalog ({what}).", "Read your own tables, or INFORMATION_SCHEMA for the schema.");

    private static ValidationIssue Outside(string what) =>
        ValidationIssue.Error(IssueCodes.QueryReachesOutside, $"The query uses {what}, which reaches outside this database.", "Read only tables of the credential's database.");

    // What a read may not use inside it.
    private sealed class Inside : TSqlFragmentVisitor
    {
        public List<ValidationIssue> Issues { get; } = [];

        public override void Visit(NamedTableReference node)
        {
            var name = node.SchemaObject;
            if (name.ServerIdentifier is not null || name.DatabaseIdentifier is not null)
            {
                Issues.Add(Outside($"{string.Join('.', name.Identifiers.Select(part => part.Value))} in another database or server"));
            }
            else if (IsSys(name.SchemaIdentifier) || (CompatibilityViews.Contains(name.BaseIdentifier.Value) && name.SchemaIdentifier?.Value is null or "dbo"))
            {
                Issues.Add(Catalog(string.Join('.', name.Identifiers.Select(part => part.Value))));
            }
        }

        public override void Visit(SchemaObjectFunctionTableReference node)
        {
            var name = node.SchemaObject;
            if (name.ServerIdentifier is not null || name.DatabaseIdentifier is not null)
            {
                Issues.Add(Outside($"{string.Join('.', name.Identifiers.Select(part => part.Value))} in another database or server"));
            }
            else if (IsSys(name.SchemaIdentifier))
            {
                Issues.Add(Catalog(string.Join('.', name.Identifiers.Select(part => part.Value))));
            }
            else if (name.BaseIdentifier.Value.StartsWith("fn_", StringComparison.OrdinalIgnoreCase))
            {
                Issues.Add(Outside(name.BaseIdentifier.Value));
            }
        }

        public override void Visit(FunctionCall node)
        {
            if (node.CallTarget is MultiPartIdentifierCallTarget { MultiPartIdentifier.Identifiers: [var schema, ..] } && IsSys(schema))
            {
                Issues.Add(Catalog($"sys.{node.FunctionName.Value}"));
            }
            else if (node.FunctionName.Value.StartsWith("fn_", StringComparison.OrdinalIgnoreCase) || node.FunctionName.Value.StartsWith("xp_", StringComparison.OrdinalIgnoreCase))
            {
                Issues.Add(Outside(node.FunctionName.Value));
            }
        }

        public override void Visit(TableReference node)
        {
            // OPENROWSET, OPENQUERY, OPENDATASOURCE (ad hoc), OPENXML, BULK and the internal rowsets read files or other servers.
            var type = node.GetType().Name;
            if ((type.StartsWith("Open", StringComparison.Ordinal) && type != nameof(OpenJsonTableReference)) || type.StartsWith("AdHoc", StringComparison.Ordinal)
                || type.StartsWith("Bulk", StringComparison.Ordinal) || type.StartsWith("InternalOpenRowset", StringComparison.Ordinal))
            {
                Issues.Add(Outside(type.Replace("TableReference", string.Empty, StringComparison.Ordinal).ToUpperInvariant()));
            }
        }

        public override void Visit(GlobalVariableExpression node) => Issues.Add(Catalog(node.Name));

        public override void Visit(NextValueForExpression node) =>
            Issues.Add(ValidationIssue.Error(IssueCodes.QueryNotARead, "NEXT VALUE FOR changes a sequence; a query here only reads.", "Read the rows without taking a sequence value."));

        private static bool IsSys(Identifier? schema) => string.Equals(schema?.Value, "sys", StringComparison.OrdinalIgnoreCase);
    }
}
