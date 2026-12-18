using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.Infrastructure.Tables;
using NeuRail.TestKit;

namespace NeuRail.Infrastructure.Tests.Tables;

/// <summary>
/// QueryGuard with the SQL Server dialect on ScriptDom (DEC-075): the corpus in
/// <c>Fixtures/QueryGuard/sqlserver.corpus.txt</c>, with M11's bypasses, INFORMATION_SCHEMA allowed and sys.* refused (R10).
/// </summary>
public sealed class SqlServerQueryDialectTests
{
    private static readonly SqlServerQueryDialect Dialect = new();

    public static TheoryData<string> Allowed => [.. QueryCorpus.AllowedQueries(SqlServerQueryDialect.DialectId)];

    public static TheoryData<string, string> Refused
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var (code, query) in QueryCorpus.RefusedQueries(SqlServerQueryDialect.DialectId))
            {
                data.Add(code, query);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Allowed))]
    public void Check_CorpusRead_HasNoError(string query) =>
        Assert.DoesNotContain(QueryGuard.Check(query, Dialect), issue => issue.Severity == IssueSeverity.Error);

    [Theory]
    [MemberData(nameof(Refused))]
    public void Check_CorpusRefusal_GivesItsCode(string code, string query) =>
        Assert.Contains(QueryGuard.Check(query, Dialect), issue => issue.Code == code && issue.Severity == IssueSeverity.Error);

    [Fact]
    public void Corpus_HasEnoughCases()
    {
        Assert.True(QueryCorpus.AllowedQueries(SqlServerQueryDialect.DialectId).Count() >= 40);
        Assert.True(QueryCorpus.RefusedQueries(SqlServerQueryDialect.DialectId).Count() >= 80);
    }

    [Fact]
    public void Analyze_ParseError_SaysWhere()
    {
        var issue = Assert.Single(Dialect.Analyze("SELECT FROM WHERE").Issues);

        Assert.Equal(IssueCodes.QueryUnreadable, issue.Code);
        Assert.Contains("line 1", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Analyze_Parameter_IsAParameterToken() =>
        Assert.Contains(Dialect.Analyze("SELECT a FROM t WHERE c = @p1").Tokens, token => token.Kind == QueryTokenKind.Parameter && token.Text == "@p1");
}
