using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;
using NeuRail.TestKit;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>
/// QueryGuard with the SQLite dialect (DEC-075): the corpus in <c>Fixtures/QueryGuard/sqlite.corpus.txt</c>, which keeps
/// M11's SqlAllowList cases with their new codes, and the tokenizer.
/// </summary>
public sealed class SqliteQueryDialectTests
{
    private static readonly SqliteQueryDialect Dialect = new();

    public static TheoryData<string> Allowed => [.. QueryCorpus.AllowedQueries(SqliteQueryDialect.DialectId)];

    public static TheoryData<string, string> Refused
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var (code, query) in QueryCorpus.RefusedQueries(SqliteQueryDialect.DialectId))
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
        Assert.True(QueryCorpus.AllowedQueries(SqliteQueryDialect.DialectId).Count() >= 40);
        Assert.True(QueryCorpus.RefusedQueries(SqliteQueryDialect.DialectId).Count() >= 80);
    }

    [Fact]
    public void Tokenize_CommentsTextAndQuotedNames_AreTokensOfTheirOwn()
    {
        var analysis = Dialect.Analyze("SELECT 'a;b', \"c\" /*;*/ FROM [d] -- e");
        var tokens = analysis.Tokens;

        Assert.Empty(analysis.Issues);
        Assert.Equal(
            [QueryTokenKind.Word, QueryTokenKind.Text, QueryTokenKind.Punctuation, QueryTokenKind.QuotedName, QueryTokenKind.Comment, QueryTokenKind.Word, QueryTokenKind.QuotedName, QueryTokenKind.Comment],
            tokens.Select(token => token.Kind));
        Assert.Equal("a;b", tokens[1].Value);
        Assert.Equal("d", tokens[6].Value);
    }

    [Fact]
    public void Analyze_WithThenSelect_IsOneRead()
    {
        var analysis = Dialect.Analyze("WITH x AS (SELECT 1) SELECT * FROM x");

        var statement = Assert.Single(analysis.Statements);
        Assert.Equal(QueryStatementKind.Read, statement.Kind);
    }
}
