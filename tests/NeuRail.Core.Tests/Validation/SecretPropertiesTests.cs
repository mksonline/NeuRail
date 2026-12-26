using System.Text.Json.Nodes;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Validation;

/// <summary>The rule Check and export share for a secret typed into a property (R4.5, DEC-109).</summary>
public sealed class SecretPropertiesTests
{
    private const string Key = "sk-abcdefghijklmnop1234";

    [Fact]
    public void Find_KeyInAProperty_NamesTheWidgetAndPropertyButNeverTheValue()
    {
        var workflow = Workflow(Node("in", null, new JsonObject { ["value"] = "World" }), Node("http", "Call the API", new JsonObject { ["url"] = "https://api.example.com", ["token"] = Key }));

        var issue = Assert.Single(SecretProperties.Find(workflow, IssueSeverity.Warning));

        Assert.Equal((IssueCodes.SecretInProperty, IssueSeverity.Warning), (issue.Code, issue.Severity));
        Assert.Equal("Call the API: the property \"token\" holds what looks like a secret.", issue.Message);
        Assert.Equal("widgets[1].properties.token", issue.Path);
        Assert.Equal(SecretProperties.Recommendation, issue.Recommendation);
        Assert.DoesNotContain(Key, issue.ToString(), StringComparison.Ordinal);
    }

    // The title of a Text Output was a property; the name of a result is where it went (DEC-168).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Find_KeyInTheNameOfAResult_IsFound(bool byOutput)
    {
        var result = byOutput ? new ResultSettings { Outputs = new Dictionary<string, string> { ["yes"] = Key } } : new ResultSettings { Name = Key };

        var issue = Assert.Single(SecretProperties.Find(Workflow(Node("llm", null, []) with { Result = result }), IssueSeverity.Warning));

        Assert.Equal((IssueCodes.SecretInProperty, "widgets[0].result", "llm: the name of its result holds what looks like a secret."), (issue.Code, issue.Path, issue.Message));
    }

    // A row of Variables is a name and a value; a reference to a key is where the value belongs (R9.9).
    [Theory]
    [InlineData("Password", "Hunter2!x", 1)]
    [InlineData("Password", "$api:Crm", 0)]
    [InlineData("Region", "Hunter2!x", 0)]
    public void Find_ARowNamedAfterASecret_CountsItsName(string name, string value, int expected)
    {
        var rows = new JsonObject { ["rows"] = new JsonArray(new JsonObject { ["name"] = name, ["value"] = value }) };

        Assert.Equal(expected, SecretProperties.Find(Workflow(Node("start", null, rows)), IssueSeverity.Warning).Count);
    }

    [Fact]
    public void Find_KeyInsideAListOrObject_IsFoundAndNamedAfterTheWidgetId()
    {
        var headers = new JsonArray(new JsonObject { ["name"] = "Authorization", ["value"] = "Bearer abcdefghijklmnopqrstuvwxyz" });
        var workflow = Workflow(Node("http", null, new JsonObject { ["headers"] = headers, ["retries"] = 3, ["options"] = new JsonObject { ["note"] = "plain" } }));

        var issue = Assert.Single(SecretProperties.Find(workflow, IssueSeverity.Error));

        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal("http: the property \"headers\" holds what looks like a secret.", issue.Message);
    }

    [Theory]
    [InlineData("$api:OpenAI")]
    [InlineData("$var:token")]
    [InlineData("Summarize in 3 bullets: {{text}}")]
    [InlineData("SELECT name FROM users WHERE uid = @p1 AND host = 'x';")]
    [InlineData("SELECT * FROM logins WHERE password = @password")]
    [InlineData("Ask the user for the password = the one on the card.")]
    [InlineData("Server=db;Database=shop;User ID=reader;Password=$var:dbPassword;")]
    [InlineData("")]
    public void Find_ReferenceOrOrdinaryText_IsNoIssue(string value) =>
        Assert.Empty(SecretProperties.Find(Workflow(Node("a", null, new JsonObject { ["value"] = value })), IssueSeverity.Warning));

    [Theory]
    [InlineData("Server=db;Database=shop;User ID=reader;Password=hunter2secret;")]
    [InlineData("https://reader:hunter2secret@example.com/feed")]
    [InlineData("api_key: abcd1234efgh5678")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----")]
    public void Find_PastedConnectionStringUrlOrKey_IsAnIssue(string value) =>
        Assert.Single(SecretProperties.Find(Workflow(Node("a", null, new JsonObject { ["value"] = value })), IssueSeverity.Warning));

    [Fact]
    public void Find_WidgetWithoutProperties_IsNoIssue() => Assert.Empty(SecretProperties.Find(Workflow(Node("a", null, null)), IssueSeverity.Warning));

    private static WidgetNode Node(string id, string? label, JsonObject? properties) =>
        new() { Id = id, Type = "test.any", Version = 1, Label = label, Position = new Position(0, 0), Properties = properties };

    private static WorkflowDocument Workflow(params WidgetNode[] widgets) => new() { Id = "main", Name = "Main", Widgets = [.. widgets], Links = [] };
}
