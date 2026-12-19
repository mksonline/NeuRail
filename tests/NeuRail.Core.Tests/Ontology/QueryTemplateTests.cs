using NeuRail.Core.Ontology;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Ontology;

/// <summary>A query's fills become named parameters (C4, DEC-075), never pasted text.</summary>
public sealed class QueryTemplateTests
{
    [Fact]
    public void Parameterize_NoFills_KeepsTheText()
    {
        var query = QueryTemplate.Parameterize("SELECT a FROM t WHERE b = @b");

        Assert.Equal(("SELECT a FROM t WHERE b = @b", 0, (ValidationIssue?)null), (query.Text, query.Fills.Count, query.Problem));
    }

    [Fact]
    public void Parameterize_ItemAndVariable_BecomeParametersInOrder()
    {
        var query = QueryTemplate.Parameterize("SELECT a FROM t WHERE client = {{item}} AND region = $var:Region");

        Assert.Equal("SELECT a FROM t WHERE client = @p1 AND region = @p2", query.Text);
        Assert.Equal([new QueryFill("p1", "{{item}}"), new QueryFill("p2", "$var:Region")], query.Fills);
    }

    [Fact]
    public void Parameterize_SameFillTwice_ReusesItsParameter()
    {
        var query = QueryTemplate.Parameterize("SELECT a FROM t WHERE b = {{item}} OR c = {{item}}");

        Assert.Equal("SELECT a FROM t WHERE b = @p1 OR c = @p1", query.Text);
        Assert.Single(query.Fills);
    }

    [Fact]
    public void Parameterize_ParameterNameAlreadyUsed_PicksAnother()
    {
        var query = QueryTemplate.Parameterize("SELECT a FROM t WHERE b = @p1 AND c = {{index}}");

        Assert.Equal("SELECT a FROM t WHERE b = @p1 AND c = @p2", query.Text);
        Assert.Equal("p2", Assert.Single(query.Fills).Name);
    }

    [Theory]
    [InlineData("SELECT a FROM t WHERE b LIKE '%{{item}}%'", "%{{item}}%")]
    [InlineData("SELECT a FROM t WHERE b = N'{{item}}'", "{{item}}")]
    [InlineData("SELECT a FROM t WHERE b = 'it''s {{item}}'", "it's {{item}}")]
    public void Parameterize_FillInsideText_BindsTheWholeTextAsOneParameter(string text, string template)
    {
        var query = QueryTemplate.Parameterize(text);

        Assert.EndsWith("@p1", query.Text, StringComparison.Ordinal);
        Assert.Equal(template, Assert.Single(query.Fills).Template);
    }

    [Theory]
    [InlineData("SELECT a FROM \"{{item}}\"")]
    [InlineData("SELECT a FROM [{{item}}]")]
    [InlineData("SELECT a FROM `$var:Table`")]
    public void Parameterize_FillAsAName_IsRefused(string text) =>
        Assert.Equal(IssueCodes.QueryFillAsName, QueryTemplate.Parameterize(text).Problem?.Code);

    [Fact]
    public void Parameterize_FillInAComment_StaysAsWritten()
    {
        var query = QueryTemplate.Parameterize("SELECT a FROM t -- for {{item}}\nWHERE b = {{item}}");

        Assert.Equal("SELECT a FROM t -- for {{item}}\nWHERE b = @p1", query.Text);
    }

    [Fact]
    public void Parameterize_HostileItem_NeverReachesTheText()
    {
        var query = QueryTemplate.Parameterize("SELECT a FROM t WHERE client = {{item}}");

        Assert.DoesNotContain("{{", query.Text, StringComparison.Ordinal);
        Assert.Equal("{{item}}", Assert.Single(query.Fills).Template);
    }

    [Theory]
    [InlineData("WHERE a = {{item}}", true)]
    [InlineData("WHERE a = {{index}}", true)]
    [InlineData("WHERE a = $var:Client", true)]
    [InlineData("WHERE a = @p1", false)]
    public void HasFills_Text_SaysWhetherItHasOne(string text, bool expected) => Assert.Equal(expected, QueryTemplate.HasFills(text));

    [Fact]
    public void Parameterize_Null_Throws() => Assert.Throws<ArgumentNullException>(() => QueryTemplate.Parameterize(null!));
}
