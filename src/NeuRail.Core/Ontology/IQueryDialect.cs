using NeuRail.Core.Validation;

namespace NeuRail.Core.Ontology;

/// <summary>
/// Reads queries of one language for <see cref="QueryGuard"/> (R2.24, spec §5.5a): it splits a query into statements
/// and tokens and reports what only its language knows (a syntax error, a system catalog, a function that reaches
/// files or servers). The SQLite dialect lives in Core and runs in the browser too; the SQL Server dialect parses T-SQL
/// on the server (C1). A dialect is stateless and safe to share.
/// </summary>
public interface IQueryDialect
{
    /// <summary>The dialect's id, the database engine's name: <c>sqlite</c> or <c>sqlserver</c>.</summary>
    string Id { get; }

    /// <summary>Reads a query.</summary>
    /// <param name="query">The query, not empty and within <see cref="QueryGuard.MaxLength"/>.</param>
    /// <returns>What the query holds, with the dialect's own errors.</returns>
    QueryAnalysis Analyze(string query);
}

/// <summary>
/// An extra check QueryGuard runs after its own, such as the ontology check (only confirmed tables and links, M11.2b):
/// a package adds one through <see cref="QueryGuardOptions.Rules"/>.
/// </summary>
public interface IQueryGuardRule
{
    /// <summary>Checks a query the dialect read without errors.</summary>
    /// <param name="analysis">What the query holds.</param>
    /// <returns>The problems found; none when the query passes.</returns>
    IEnumerable<ValidationIssue> Check(QueryAnalysis analysis);
}

/// <summary>What a dialect read from a query.</summary>
public sealed record QueryAnalysis
{
    /// <summary>The tokens in order, comments included, without spaces.</summary>
    public required IReadOnlyList<QueryToken> Tokens { get; init; }

    /// <summary>The statements in order; more than one is refused.</summary>
    public required IReadOnlyList<QueryStatement> Statements { get; init; }

    /// <summary>The dialect's own problems, such as a syntax error (FCH7412) or a system catalog (FCH7406).</summary>
    public IReadOnlyList<ValidationIssue> Issues { get; init; } = [];
}

/// <summary>A statement of a query.</summary>
/// <param name="Kind">What it does.</param>
/// <param name="Keyword">The word that says so, such as <c>SELECT</c> or <c>DELETE</c>, in capitals.</param>
/// <param name="Start">Where it starts in the query, from 0.</param>
public sealed record QueryStatement(QueryStatementKind Kind, string Keyword, int Start);

/// <summary>What a statement does.</summary>
public enum QueryStatementKind
{
    /// <summary>Reads only: <c>SELECT</c>, <c>WITH</c> … <c>SELECT</c>, <c>VALUES</c>.</summary>
    Read,

    /// <summary>Changes rows: <c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c>, <c>MERGE</c>, <c>SELECT … INTO</c>.</summary>
    Write,

    /// <summary>Changes the schema: <c>CREATE</c>, <c>ALTER</c>, <c>DROP</c>, <c>TRUNCATE</c>.</summary>
    Schema,

    /// <summary>Runs code or another query: <c>EXEC</c>, <c>EXECUTE</c>.</summary>
    Code,

    /// <summary>Controls a transaction: <c>BEGIN</c>, <c>COMMIT</c>, <c>ROLLBACK</c>.</summary>
    Transaction,

    /// <summary>Changes a setting or the connection: <c>SET</c>, <c>PRAGMA</c>, <c>ATTACH</c>, <c>USE</c>, <c>DECLARE</c>.</summary>
    Setting,

    /// <summary>Anything else, such as <c>WAITFOR</c> or <c>EXPLAIN</c>.</summary>
    Other,
}

/// <summary>A token of a query.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Text">The token as written.</param>
/// <param name="Start">Where it starts in the query, from 0.</param>
/// <param name="Value">
/// For <see cref="QueryTokenKind.Text"/>, the text without quotes; for <see cref="QueryTokenKind.QuotedName"/>, the name
/// without quotes; for <see cref="QueryTokenKind.Comment"/>, the comment without its marks; otherwise <paramref name="Text"/>.
/// </param>
public sealed record QueryToken(QueryTokenKind Kind, string Text, int Start, string Value)
{
    /// <summary>Whether the token is the word <paramref name="word"/>, ignoring case.</summary>
    /// <param name="word">The word, such as <c>SELECT</c>.</param>
    /// <returns><see langword="true"/> for that word.</returns>
    public bool Is(string word) => Kind == QueryTokenKind.Word && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);
}

/// <summary>What a <see cref="QueryToken"/> is.</summary>
public enum QueryTokenKind
{
    /// <summary>A keyword or a plain name.</summary>
    Word,

    /// <summary>A name in quotes or brackets.</summary>
    QuotedName,

    /// <summary>A text literal.</summary>
    Text,

    /// <summary>A number literal (also hexadecimal or money).</summary>
    Number,

    /// <summary>A parameter or variable, such as <c>@p1</c>.</summary>
    Parameter,

    /// <summary>An operator, such as <c>=</c>, <c>&lt;=</c> or <c>*</c>.</summary>
    Operator,

    /// <summary>Punctuation: <c>(</c>, <c>)</c>, <c>,</c>, <c>.</c> or <c>;</c>.</summary>
    Punctuation,

    /// <summary>A comment.</summary>
    Comment,
}
