using NeuRail.Core.Ontology;
using NeuRail.Core.Services;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>QueryGuard (DEC-075): one test per code, the options and the rule seam for the ontology check (M11.2b).</summary>
public sealed class QueryGuardTests
{
    private static readonly SqliteQueryDialect Sqlite = new();

    private static readonly QueryGuardOptions Capped = new() { RowsCapped = true };

    [Theory]
    [InlineData("DELETE FROM t", IssueCodes.QueryNotARead)]
    [InlineData("EXEC('SELECT 1')", IssueCodes.QueryDynamic)]
    [InlineData("SELECT 1; SELECT 2", IssueCodes.QueryManyStatements)]
    [InlineData("SELECT a FROM t -- AND paid = 0", IssueCodes.QueryHiddenComment)]
    [InlineData("SELECT * FROM sqlite_master", IssueCodes.QuerySystemCatalog)]
    [InlineData("SELECT load_extension('x')", IssueCodes.QueryReachesOutside)]
    [InlineData("SELECT 'open", IssueCodes.QueryUnreadable)]
    [InlineData("", IssueCodes.QueryEmptyOrTooLong)]
    [InlineData("-- a note", IssueCodes.QueryEmptyOrTooLong)]
    public void Check_Refused_GivesTheError(string query, string code)
    {
        var issue = Assert.Single(QueryGuard.Check(query, Sqlite, Capped), issue => issue.Code == code);

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.False(string.IsNullOrWhiteSpace(issue.Recommendation));
    }

    [Fact]
    public void Check_TooLong_SaysTheLimit()
    {
        var issue = Assert.Single(QueryGuard.Check("SELECT " + new string('a', DataTableQuery.MaxSqlLength), Sqlite));

        Assert.Equal(IssueCodes.QueryEmptyOrTooLong, issue.Code);
        Assert.Contains("characters", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_Unreadable_StopsBeforeTheOtherChecks() =>
        Assert.Equal([IssueCodes.QueryUnreadable], QueryGuard.Check("DELETE FROM t WHERE a = 'open", Sqlite).Select(issue => issue.Code));

    [Fact]
    public void Check_LiteralWhereParametersAreRequired_GivesFch7405()
    {
        var issues = QueryGuard.Check("SELECT a FROM t WHERE b = 'Acme'", Sqlite, Capped with { RequireParameters = true });

        Assert.Equal(IssueCodes.QueryLiteralValue, Assert.Single(issues).Code);
    }

    [Fact]
    public void Check_ParametersWhereRequired_IsFine() =>
        Assert.Empty(QueryGuard.Check("SELECT a FROM t WHERE b = @p1", Sqlite, Capped with { RequireParameters = true }));

    [Theory]
    [InlineData("SELECT a FROM t", IssueCodes.QueryNoRowLimit)]
    public void Check_NoRowLimitWhenTheReaderDoesntCap_Warns(string query, string code) =>
        Assert.Equal(IssueSeverity.Warning, Assert.Single(QueryGuard.Check(query, Sqlite), issue => issue.Code == code).Severity);

    [Theory]
    [InlineData("SELECT a FROM t")]
    [InlineData("SELECT a FROM t LIMIT 5")]
    public void Check_RowsCappedOrLimited_HasNoRowLimitWarning(string query) =>
        Assert.DoesNotContain(QueryGuard.Check(query, Sqlite, query.Contains("LIMIT", StringComparison.Ordinal) ? QueryGuardOptions.Default : Capped), issue => issue.Code == IssueCodes.QueryNoRowLimit);

    [Theory]
    [InlineData("SELECT * FROM t", IssueCodes.QuerySelectStar)]
    [InlineData("SELECT t.* FROM t", IssueCodes.QuerySelectStar)]
    [InlineData("SELECT a FROM t JOIN u ON u.id = t.u_id", IssueCodes.QueryJoinWithoutFilter)]
    [InlineData("SELECT a FROM t CROSS JOIN u WHERE a = 1", IssueCodes.QueryCrossProduct)]
    [InlineData("SELECT a FROM t, u", IssueCodes.QueryCrossProduct)]
    [InlineData("SELECT a FROM t JOIN u ON 1 = 1 WHERE a = 2", IssueCodes.QueryCrossProduct)]
    [InlineData("SELECT a FROM t WHERE amount = '42'", IssueCodes.QueryNumberAsText)]
    [InlineData("SELECT a FROM t WHERE day >= '2026-03-01'", IssueCodes.QueryOpenDateRange)]
    [InlineData("SELECT a FROM t WHERE '2026-03-01' > day", IssueCodes.QueryOpenDateRange)]
    public void Check_LikelyMistake_Warns(string query, string code) =>
        Assert.Equal(IssueSeverity.Warning, Assert.Single(QueryGuard.Check(query, Sqlite, Capped), issue => issue.Code == code).Severity);

    [Theory]
    [InlineData("SELECT a, b FROM t WHERE day >= '2026-03-01' AND day < '2026-04-01'")]
    [InlineData("SELECT a FROM t WHERE day BETWEEN '2026-03-01' AND '2026-04-01'")]
    [InlineData("SELECT a FROM t, u WHERE u.id = t.u_id")]
    [InlineData("SELECT a FROM t JOIN u ON u.id = t.u_id WHERE a = @p1")]
    [InlineData("SELECT a FROM t WHERE name = 'Acme'")]
    [InlineData("SELECT count(*) FROM t")]
    public void Check_CarefulRead_HasNoWarning(string query) => Assert.Empty(QueryGuard.Check(query, Sqlite, Capped));

    [Fact]
    public void Check_Error_GivesNoWarnings() =>
        Assert.All(QueryGuard.Check("SELECT * FROM t; SELECT * FROM u", Sqlite), issue => Assert.Equal(IssueSeverity.Error, issue.Severity));

    [Fact]
    public void Check_Rule_RunsWhenTheGuardPasses()
    {
        var rule = new RefuseEverything();

        var issues = QueryGuard.Check("SELECT a FROM t", Sqlite, Capped with { Rules = [rule] });

        Assert.Equal("FCH7407", Assert.Single(issues).Code);
        Assert.Equal(1, rule.Calls);
    }

    [Fact]
    public void Check_Rule_IsSkippedWhenTheGuardRefuses()
    {
        var rule = new RefuseEverything();

        QueryGuard.Check("DELETE FROM t", Sqlite, Capped with { Rules = [rule] });

        Assert.Equal(0, rule.Calls);
    }

    [Fact]
    public void Check_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => QueryGuard.Check(null!, Sqlite));
        Assert.Throws<ArgumentNullException>(() => QueryGuard.Check("SELECT 1", null!));
    }

    // Stands in for the ontology check of M11.2b, which plugs in through QueryGuardOptions.Rules.
    private sealed class RefuseEverything : IQueryGuardRule
    {
        public int Calls { get; private set; }

        public IEnumerable<ValidationIssue> Check(QueryAnalysis analysis)
        {
            Calls++;
            return [ValidationIssue.Error("FCH7407", "Not in the ontology.", "Pick a table the ontology knows.")];
        }
    }
}
