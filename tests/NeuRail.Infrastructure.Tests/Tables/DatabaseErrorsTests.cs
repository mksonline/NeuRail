using NeuRail.Infrastructure.Tables;
using NeuRail.TestKit;
using Microsoft.Extensions.Logging;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// Safe database errors (R4.4, DEC-110), over recorded SQL Server and SQLite errors so no database server is needed:
/// an error that can quote a value becomes a generic message with a reference id, and the full text goes to the
/// server log under that id; an unknown table or column, or a syntax error, still says what is wrong.
/// </summary>
public sealed class DatabaseErrorsTests
{
    private const string Ssn = "123-45-6789";

    // What the user wrote: the misspelt names below are in it, the values a database might quote are not.
    private static readonly string Statement = $"SELECT emial, c.emial FROM dbo.Custmers AS c, Custmers FORM x WHERE y {new string('x', 500)}";

    [Theory]
    [InlineData(208, "Invalid object name 'dbo.Custmers'.", "it has no table named \"dbo.Custmers\".")]
    [InlineData(207, "Invalid column name 'emial'.", "it has no column named \"emial\".")]
    [InlineData(4104, "The multi-part identifier \"c.emial\" could not be bound.", "it doesn't have a column the statement names.")]
    [InlineData(102, "Incorrect syntax near 'FORM'.", "the statement has a syntax error near \"FORM\".")]
    [InlineData(156, "Incorrect syntax near the keyword 'WHERE'.", "the statement has a syntax error near \"WHERE\".")]
    [InlineData(208, "Invalid object name.", "it doesn't have a table the statement names.")]
    [InlineData(102, "Incorrect syntax.", "the statement has a syntax error.")]
    public void SqlServerDetail_ErrorThatNamesOnlyTheStatement_SaysWhatIsWrong(int number, string message, string expected) =>
        Assert.Equal(expected, DatabaseErrors.SqlServerDetail(number, message, Statement));

    [Theory]
    [InlineData(245, "Conversion failed when converting the varchar value '123-45-6789' to data type int.")]
    [InlineData(8114, "Error converting data type varchar to numeric.")]
    [InlineData(241, "Conversion failed when converting date and/or time from character string.")]
    [InlineData(2627, "Violation of PRIMARY KEY constraint 'PK_People'. The duplicate key value is (123-45-6789).")]
    [InlineData(8152, "String or binary data would be truncated in table 'People', column 'ssn'. Truncated value: '123-45'.")]
    [InlineData(50000, "ana@example.com")]
    public void SqlServerDetail_ErrorThatCanQuoteAValue_HasNoDetail(int number, string message) =>
        Assert.Null(DatabaseErrors.SqlServerDetail(number, message, Statement));

    [Theory]
    [InlineData("SQLite Error 1: 'no such table: Custmers'.", "it has no table named \"Custmers\".")]
    [InlineData("SQLite Error 1: 'no such column: emial'.", "it has no column named \"emial\".")]
    [InlineData("SQLite Error 1: 'near \"FORM\": syntax error'.", "the statement has a syntax error near \"FORM\".")]
    [InlineData("no such column: c.emial", "it has no column named \"c.emial\".")]
    [InlineData("SQLite Error 1: 'no such column: EMIAL'.", "it has no column named \"EMIAL\".")]
    public void SqliteDetail_ErrorThatNamesOnlyTheStatement_SaysWhatIsWrong(string message, string expected) =>
        Assert.Equal(expected, DatabaseErrors.SqliteDetail(message, Statement));

    [Theory]
    [InlineData("SQLite Error 19: 'UNIQUE constraint failed: People.ssn'.")]
    [InlineData("SQLite Error 1: 'integer overflow'.")]
    [InlineData("SQLite Error 18: 'string or blob too big'.")]
    [InlineData("SQLite Error 1: 'custom function said 123-45-6789'.")]
    public void SqliteDetail_AnyOtherError_HasNoDetail(string message) => Assert.Null(DatabaseErrors.SqliteDetail(message, Statement));

    // A full-text MATCH expression built from a column reports its tokens as unknown columns: the "name" is data.
    [Theory]
    [InlineData("SQLite Error 1: 'no such column: 123-45-6789'.")]
    [InlineData("SQLite Error 1: 'no such table: ana@example.com'.")]
    [InlineData("SQLite Error 1: 'near \"4111111111111111\": syntax error'.")]
    public void SqliteDetail_NameTheStatementDidNotWrite_HasNoDetail(string message) => Assert.Null(DatabaseErrors.SqliteDetail(message, Statement));

    [Fact]
    public void SqliteDetail_NoStatement_HasNoDetail() => Assert.Null(DatabaseErrors.SqliteDetail("SQLite Error 1: 'no such column: emial'.", null));

    [Theory]
    [InlineData(207, "Invalid column name '123-45-6789'.", "it doesn't have a column the statement names.")]
    [InlineData(208, "Invalid object name 'ana@example.com'.", "it doesn't have a table the statement names.")]
    [InlineData(102, "Incorrect syntax near '4111111111111111'.", "the statement has a syntax error.")]
    public void SqlServerDetail_NameTheStatementDidNotWrite_IsNotRepeated(int number, string message, string expected) =>
        Assert.Equal(expected, DatabaseErrors.SqlServerDetail(number, message, Statement));

    [Fact]
    public void SqlServer_ConversionThatQuotesAValue_IsGenericWithAReferenceAndTheFullTextIsLogged()
    {
        var logger = new TestLogger();
        var thrown = new InvalidOperationException($"Conversion failed when converting the varchar value '{Ssn}' to data type int.");

        var failure = DatabaseErrors.SqlServer(245, thrown.Message, Statement, thrown, logger);

        Assert.DoesNotContain(Ssn, failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Ssn, failure.Recommendation ?? string.Empty, StringComparison.Ordinal);
        Assert.Null(failure.InnerException);
        Assert.Matches("^SQL Server couldn't run the statement \\(reference [0-9a-f]{8}\\)\\.$", failure.Message);
        var reference = failure.Message[^10..^2];
        var logged = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, logged.Level);
        Assert.Contains(reference, logged.Message, StringComparison.Ordinal);
        Assert.Same(thrown, logged.Exception);
    }

    [Fact]
    public void Sqlite_UnknownColumn_NamesItAndLogsNothing()
    {
        var logger = new TestLogger();

        var failure = DatabaseErrors.Sqlite("SQLite Error 1: 'no such column: emial'.", Statement, new InvalidOperationException("x"), logger);

        Assert.Equal("SQLite couldn't run the statement: it has no column named \"emial\".", failure.Message);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void SqlServerDetail_VeryLongName_IsCut() =>
        Assert.Equal($"it has no table named \"{new string('x', 128)}\".", DatabaseErrors.SqlServerDetail(208, $"Invalid object name '{new string('x', 500)}'.", Statement));
}
