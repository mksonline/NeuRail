using System.Security.Cryptography;
using System.Text.RegularExpressions;
using NeuRail.Core.Widgets;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Tables;

/// <summary>
/// What a run says when a database refuses a statement (DEC-110). A database's own error text can quote data: a
/// conversion that fails on a value names the value, and so undoes column masking. So the text never reaches a run
/// event, the run history, the terminal or an export. A failure that only names what the statement itself wrote (an
/// unknown table or column, a syntax error) gets a message in NeuRail's words with that name. Every other failure
/// gets a generic message with a reference id, and the server log holds the database's full text under that id.
/// </summary>
internal static partial class DatabaseErrors
{
    private const string Hint = "Check the table and column names, and that the statement only reads.";

    /// <summary>The failure of a SQLite statement.</summary>
    /// <param name="message">SQLite's message.</param>
    /// <param name="statement">The statement that failed, or <see langword="null"/> when it isn't one the user wrote.</param>
    /// <param name="exception">The exception, for the log.</param>
    /// <param name="logger">The server log.</param>
    /// <returns>The failure to throw.</returns>
    public static WidgetException Sqlite(string message, string? statement, Exception exception, ILogger logger) =>
        Failure("SQLite", SqliteDetail(message, statement), exception, logger);

    /// <summary>The failure of a SQL Server statement.</summary>
    /// <param name="number">SQL Server's error number.</param>
    /// <param name="message">SQL Server's message.</param>
    /// <param name="statement">The statement that failed, or <see langword="null"/> when it isn't one the user wrote.</param>
    /// <param name="exception">The exception, for the log.</param>
    /// <param name="logger">The server log.</param>
    /// <returns>The failure to throw.</returns>
    public static WidgetException SqlServer(int number, string message, string? statement, Exception exception, ILogger logger) =>
        Failure("SQL Server", SqlServerDetail(number, message, statement), exception, logger);

    /// <summary>
    /// What is wrong with a SQLite statement when its message names a table, a column or a token that the statement
    /// itself wrote; else <see langword="null"/>. A name the statement doesn't hold can come from data (a full-text
    /// MATCH expression built from a column reports its tokens as unknown columns), so it is never repeated.
    /// </summary>
    /// <param name="message">SQLite's message.</param>
    /// <param name="statement">The statement that failed, or <see langword="null"/>.</param>
    /// <returns>The detail in NeuRail's words, or <see langword="null"/> when the message could quote data.</returns>
    internal static string? SqliteDetail(string message, string? statement)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (SqliteNoTable().Match(message) is { Success: true } table)
        {
            return Written(Name(table), statement) is { } name ? $"it has no table named \"{name}\"." : null;
        }

        if (SqliteNoColumn().Match(message) is { Success: true } column)
        {
            return Written(Name(column), statement) is { } name ? $"it has no column named \"{name}\"." : null;
        }

        return SqliteSyntax().Match(message) is { Success: true } syntax && Written(Name(syntax), statement) is { } near
            ? $"the statement has a syntax error near \"{near}\"."
            : null;
    }

    /// <summary>
    /// What is wrong with a SQL Server statement when its error is about a table, a column or the syntax; else
    /// <see langword="null"/>. The name is repeated only when the statement itself wrote it.
    /// </summary>
    /// <param name="number">SQL Server's error number.</param>
    /// <param name="message">SQL Server's message.</param>
    /// <param name="statement">The statement that failed, or <see langword="null"/>.</param>
    /// <returns>The detail in NeuRail's words, or <see langword="null"/> when the error could quote data.</returns>
    internal static string? SqlServerDetail(int number, string message, string? statement)
    {
        ArgumentNullException.ThrowIfNull(message);
        var quoted = Quoted().Match(message);
        var name = quoted.Success ? Written(Name(quoted), statement) : null;
        return number switch
        {
            // 208: invalid object name. 207: invalid column name. 4104: a multi-part identifier couldn't be bound.
            208 when name is not null => $"it has no table named \"{name}\".",
            207 or 4104 when name is not null => $"it has no column named \"{name}\".",
            // 102: incorrect syntax near a token. 156: near a keyword.
            102 or 156 when name is not null => $"the statement has a syntax error near \"{name}\".",
            208 => "it doesn't have a table the statement names.",
            207 or 4104 => "it doesn't have a column the statement names.",
            102 or 156 => "the statement has a syntax error.",
            _ => null,
        };
    }

    // The name, when the statement holds it as written; a name from anywhere else isn't repeated.
    private static string? Written(string name, string? statement) =>
        statement is not null && statement.Contains(name, StringComparison.OrdinalIgnoreCase) ? name : null;

    private static WidgetException Failure(string engine, string? detail, Exception exception, ILogger logger)
    {
        if (detail is not null)
        {
            return new WidgetException($"{engine} couldn't run the statement: {detail}", Hint);
        }

        var reference = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        Log.StatementFailed(logger, exception, engine, reference);
        return new WidgetException(
            $"{engine} couldn't run the statement (reference {reference}).",
            $"{Hint} The database's own message can quote values, so it is kept out of the run: an administrator finds it in the server log under this reference.");
    }

    // The name a message quotes, cut short: a name from the statement, never more than a name's worth of text.
    private static string Name(Match match)
    {
        var name = match.Groups[1].Value;
        return name.Length <= 128 ? name : name[..128];
    }

    [GeneratedRegex(@"^SQLite Error \d+: 'no such table: ([^']+)'\.?$|^no such table: (?<1>.+)$")]
    private static partial Regex SqliteNoTable();

    [GeneratedRegex(@"^SQLite Error \d+: 'no such column: ([^']+)'\.?$|^no such column: (?<1>.+)$")]
    private static partial Regex SqliteNoColumn();

    [GeneratedRegex("^SQLite Error \\d+: 'near \"([^\"]+)\": syntax error'\\.?$|^near \"(?<1>[^\"]+)\": syntax error$")]
    private static partial Regex SqliteSyntax();

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex Quoted();

    private static partial class Log
    {
        [LoggerMessage(EventId = 3101, Level = LogLevel.Warning, Message = "{Engine} couldn't run a Data Table statement (reference {Reference}); the database's message follows")]
        public static partial void StatementFailed(ILogger logger, Exception exception, string engine, string reference);
    }
}
