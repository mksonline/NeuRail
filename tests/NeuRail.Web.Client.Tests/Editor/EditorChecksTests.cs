using System.Text.Json.Nodes;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>What a card's badge and fields report (R1.27), including references (R1.39, R1.50).</summary>
public sealed class EditorChecksTests
{
    private readonly EditorModel _model = new(TestWidgets.All)
    {
        Names = WorkspaceNames.Of(["Audience"], ["OpenAIKey"], ["Docs"]),
    };

    private static List<string> Messages(IEnumerable<Core.Validation.ValidationIssue> issues) => [.. issues.Select(issue => issue.Message)];

    private Core.Descriptors.PropertyDescriptor FieldsProperty(string id) => TestWidgets.Fields.Properties.Single(property => property.Id == id);

    [Fact]
    public void IssuesOf_NewLlmChat_ListsTheMissingLinkAndFields()
    {
        var node = _model.AddNode("flowchemy.llm-chat", 0, 0);

        Assert.Equal(
            [$"The input \"Prompt\" of widget \"{node.Id}\" isn't linked.", "\"Connection\" is required.", "\"Model\" is required."],
            Messages(_model.IssuesOf(node)));
    }

    [Fact]
    public void IssuesOf_NumberOutOfRange_SaysTheRange()
    {
        var node = _model.AddNode("flowchemy.llm-chat", 0, 0);
        _model.SetProperty(node.Id, "temperature", JsonValue.Create(3.5));
        _model.SetProperty(node.Id, "maxOutputTokens", JsonValue.Create(0));

        var problems = Messages(_model.IssuesOf(node));

        Assert.Contains("\"Temperature\" must be a number from 0 to 2.", problems);
        Assert.Contains("\"Max output tokens\" must be at least 1.", problems);
    }

    [Fact]
    public void IssuesOf_EmptyFileObject_IsMissing()
    {
        var node = _model.AddNode("flowchemy.document-loader", 0, 0);
        _model.SetProperty(node.Id, "file", new JsonObject());

        Assert.Contains("\"File\" is required.", Messages(_model.IssuesOf(node)));
    }

    [Theory]
    [InlineData("authorization", "Bearer $api:OpenAIKey")]
    [InlineData("path", "$var:Audience.md")]
    [InlineData("store", "$store:Docs")]
    [InlineData("path", "plain text, $ alone and 4$")]
    public void IssuesOf_AllowedReference_IsFine(string property, string value)
    {
        Assert.Empty(_model.IssuesOf(FieldsProperty(property), JsonValue.Create(value)));
    }

    [Theory]
    [InlineData("path", "$api:OpenAIKey", "refers to an API key, but it doesn't send its value to a server")]
    [InlineData("path", "$store:Docs", "can't hold a document store")]
    [InlineData("path", "Hi $var:", "needs a variable name")]
    [InlineData("path", "$var:Nobody", "no variable named \"Nobody\"")]
    [InlineData("authorization", "$api:Missing", "no API key named \"Missing\". Add it on the Credentials page")]
    [InlineData("store", "$store:Elsewhere", "Add it on the Document Stores page")]
    public void IssuesOf_ReferenceProblem_SaysWhatToDo(string property, string value, string expected)
    {
        var issue = Assert.Single(_model.IssuesOf(FieldsProperty(property), JsonValue.Create(value)));

        Assert.Contains(expected, $"{issue.Message} {issue.Recommendation}", StringComparison.Ordinal);
    }

    [Fact]
    public void IssuesOf_ExpressionField_IsReadAsAnExpression()
    {
        // An Expression field's problems come from the model too (R4.13), so the card's badge and the field agree.
        var issue = Assert.Single(_model.IssuesOf(FieldsProperty("total"), JsonValue.Create("$api:OpenAIKey")));

        Assert.Equal((Core.Validation.IssueCodes.InvalidExpression, "total"), (issue.Code, issue.Path));
        Assert.Contains("can't read API keys", issue.Message, StringComparison.Ordinal);
        Assert.Empty(_model.IssuesOf(FieldsProperty("total"), JsonValue.Create("$var:Audience + 1")));
    }

    [Fact]
    public void IssuesOf_NamesNotLoaded_DoesntFlagUnknownNames()
    {
        var model = new EditorModel(TestWidgets.All);

        Assert.Empty(model.IssuesOf(FieldsProperty("path"), JsonValue.Create("$var:Anyone")));
    }

    [Fact]
    public void IssuesOf_KeyValueTable_ChecksItsValues()
    {
        var variables = TestWidgets.PromptTemplate.Properties.Single(property => property.Id == "variables");

        var problems = _model.IssuesOf(variables, new JsonObject { ["who"] = "$api:OpenAIKey", ["count"] = 3 });

        Assert.Contains("refers to an API key, but it doesn't send its value to a server", Assert.Single(problems).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IssuesOf_Widget_CarryCodesAndTheirProperty()
    {
        var node = _model.AddNode("flowchemy.llm-chat", 0, 0);

        var issues = _model.IssuesOf(node);

        Assert.Equal(
            [(Core.Validation.IssueCodes.RequiredInputNotLinked, null), (Core.Validation.IssueCodes.RequiredPropertyMissing, "credential"), (Core.Validation.IssueCodes.RequiredPropertyMissing, "model")],
            issues.Select(issue => (issue.Code, issue.Path)));
    }

    [Fact]
    public void Names_CompareWithoutCase()
    {
        Assert.Empty(_model.IssuesOf(FieldsProperty("path"), JsonValue.Create("$var:audience")));
        Assert.True(WorkspaceNames.Empty.Variables.Count == 0 && !WorkspaceNames.Empty.Loaded);
    }

    [Fact]
    public void Describe_GivesTheValueInWords()
    {
        var llm = _model.AddNode("flowchemy.llm-chat", 0, 0);
        var template = _model.AddNode("flowchemy.prompt-template", 0, 0);
        var fields = _model.AddNode("test.fields", 0, 0);
        var properties = TestWidgets.LlmChat.Properties.ToDictionary(property => property.Id);
        _model.SetProperty(llm.Id, "systemPrompt", JsonValue.Create(new string('x', 50)));
        _model.SetProperty(fields.Id, "enabled", JsonValue.Create(false));

        Assert.Equal("0.7", EditorModel.Describe(llm, properties["temperature"]));
        Assert.Equal("Not set", EditorModel.Describe(llm, properties["maxOutputTokens"]));
        Assert.Equal("Not set", EditorModel.Describe(llm, properties["model"]));
        Assert.Equal(40, EditorModel.Describe(llm, properties["systemPrompt"]).Length);
        Assert.Equal("None", EditorModel.Describe(template, TestWidgets.PromptTemplate.Properties[1]));
        Assert.Equal("Off", EditorModel.Describe(fields, FieldsProperty("enabled")));
        _model.SetProperty(fields.Id, "enabled", JsonValue.Create(true));
        Assert.Equal("On", EditorModel.Describe(fields, FieldsProperty("enabled")));
        _model.SetProperty(template.Id, "variables", new JsonObject { ["who"] = "x", ["when"] = "y" });
        Assert.Equal("who, when", EditorModel.Describe(template, TestWidgets.PromptTemplate.Properties[1]));
    }
}
