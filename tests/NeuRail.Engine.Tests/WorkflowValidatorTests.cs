using System.Text.Json.Nodes;
using NeuRail.Core.Validation;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

public sealed class WorkflowValidatorTests
{
    private static readonly WorkflowValidator Validator = new(Catalog);

    [Fact]
    public void Validate_AWidgetsFixForAnotherWidget_IsItsOwnOrGone()
    {
        var issues = Validator.Validate(Workflow([Node("a", "test.reporter", new JsonObject { ["count"] = -1 }), Node("other", "test.reporter")]));

        Assert.Equal([("a", new IssueFix("Clear it", "a", "count")), ("a", null)], issues.Select(issue => (issue.Target!.WidgetId!, issue.Fix)));
    }

    [Fact]
    public void Validate_ValidChain_FindsNothing()
    {
        var workflow = Workflow([Node("a", "test.source"), Node("u", "test.upper"), Node("s", "test.sink")], ("a.text", "u.text"), ("u.upper", "s.text"));

        Assert.Empty(Validator.Validate(workflow));
    }

    [Fact]
    public void Validate_DuplicateWidgetId_ReportsFch2002AtTheSecond()
    {
        var issue = Assert.Single(Validator.Validate(Workflow([Node("a", "test.source"), Node("a", "test.picky")])));

        AssertIssue(issue, IssueCodes.DuplicateId, IssueSeverity.Error, "widgets[1].id");
    }

    [Fact]
    public void Validate_MisspeltType_ReportsFch3001WithASuggestion()
    {
        var issue = Assert.Single(Validator.Validate(Workflow([Node("a", "test.sourse")])));

        AssertIssue(issue, IssueCodes.UnknownWidgetType, IssueSeverity.Error, "widgets[0].type");
        Assert.Equal("Unknown widget type \"test.sourse\".", issue.Message);
        Assert.Equal("Did you mean \"test.source\"? If it comes from a plugin, install the plugin first.", issue.Recommendation);
    }

    [Fact]
    public void Validate_UnknownTypeWithNothingClose_AsksToCheckTheSpelling()
    {
        var issue = Assert.Single(Validator.Validate(Workflow([Node("a", "acme.spreadsheet")])));

        Assert.Equal("Check the spelling. If it comes from a plugin, install the plugin first.", issue.Recommendation);
    }

    [Fact]
    public void Validate_LinkFromWidgetOfUnknownType_IsSkippedQuietly()
    {
        var workflow = Workflow([Node("x", "acme.spreadsheet"), Node("j", "test.join")], ("x.rows", "j.parts"));

        var issue = Assert.Single(Validator.Validate(workflow));

        Assert.Equal(IssueCodes.UnknownWidgetType, issue.Code);
    }

    [Fact]
    public void Validate_PropertyIssues_AreLocatedUnderTheWidgetsProperties()
    {
        var workflow = Workflow([Node("a", "test.picky", new JsonObject { ["name"] = 5 }), Node("b", "test.source", new JsonObject { ["colour"] = "red" })]);

        var issues = Validator.Validate(workflow);

        // The unreadable name keeps its empty default, which isn't reported a second time as missing (FCH3004).
        Assert.Collection(
            issues,
            issue => AssertIssue(issue, IssueCodes.InvalidPropertyValue, IssueSeverity.Error, "widgets[0].properties.name"),
            issue => AssertIssue(issue, "TEST001", IssueSeverity.Warning, "widgets[0]"),
            issue => AssertIssue(issue, IssueCodes.UnknownProperty, IssueSeverity.Warning, "widgets[1].properties.colour"));
    }

    [Fact]
    public void Validate_EmptyRequiredProperty_ReportsFch3004UnderTheWidget()
    {
        var issue = Assert.Single(Validator.Validate(Workflow([Node("a", "test.source", new JsonObject { ["value"] = " " })])));

        AssertIssue(issue, IssueCodes.RequiredPropertyMissing, IssueSeverity.Error, "widgets[0].properties.value");
    }

    [Theory]
    [InlineData("a", "j.parts", "links[0].from")]
    [InlineData("a.text", "j..parts", "links[0].to")]
    public void Validate_LinkEndNotInWidgetDotPortForm_ReportsFch2004(string from, string to, string path)
    {
        var issue = Assert.Single(Validator.Validate(Workflow([Node("a", "test.source"), Node("j", "test.join")], (from, to))));

        AssertIssue(issue, IssueCodes.InvalidLink, IssueSeverity.Error, path);
    }

    [Fact]
    public void Validate_LinkToMissingWidget_ReportsFch2005()
    {
        var issues = Validator.Validate(Workflow([Node("s", "test.sink")], ("ghost.text", "s.text")));

        AssertIssue(issues[0], IssueCodes.LinkToUnknownWidget, IssueSeverity.Error, "links[0].from");
        Assert.Contains("\"ghost\"", issues[0].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a.nope", "s.text", "links[0].from", "Widget \"a\" (Source) has no output \"nope\".", "Its outputs: text.")]
    [InlineData("a.text", "s.nope", "links[0].to", "Widget \"s\" (Sink) has no input \"nope\".", "Its inputs: text.")]
    [InlineData("s.nope", "a.nope", "links[0].to", "Widget \"a\" (Source) has no input \"nope\".", "It has no inputs.")]
    public void Validate_UnknownPort_ReportsFch4001ListingThePorts(string from, string to, string path, string message, string recommendation)
    {
        var issues = Validator.Validate(Workflow([Node("a", "test.source"), Node("s", "test.sink")], (from, to)))
            .Where(issue => issue.Code == IssueCodes.UnknownPort && issue.Path == path);

        var issue = Assert.Single(issues);
        Assert.Equal(message, issue.Message);
        Assert.Equal(recommendation, issue.Recommendation);
    }

    [Fact]
    public void Validate_SwappedLink_ReportsFch4002AtBothEnds()
    {
        var issues = Validator.Validate(Workflow([Node("a", "test.source"), Node("s", "test.sink")], ("s.text", "a.text")));

        Assert.Collection(
            issues.Where(issue => issue.Code == IssueCodes.WrongLinkDirection),
            issue =>
            {
                AssertIssue(issue, IssueCodes.WrongLinkDirection, IssueSeverity.Error, "links[0].from");
                Assert.Equal("\"s.text\" is an input, so a link can't start there.", issue.Message);
            },
            issue =>
            {
                AssertIssue(issue, IssueCodes.WrongLinkDirection, IssueSeverity.Error, "links[0].to");
                Assert.Equal("\"a.text\" is an output, so a link can't end there.", issue.Message);
            });
    }

    [Fact]
    public void Validate_TextIntoDocumentsInput_ReportsFch4003()
    {
        var issue = Assert.Single(Validator.Validate(Workflow([Node("a", "test.source"), Node("d", "test.documents-sink")], ("a.text", "d.documents"))));

        AssertIssue(issue, IssueCodes.IncompatibleDataTypes, IssueSeverity.Error, "links[0]");
        Assert.Equal("\"a.text\" sends text, but \"d.documents\" takes documents.", issue.Message);
    }

    [Fact]
    public void Validate_DocumentsIntoTextInput_IsConvertedSoValid()
    {
        Assert.Empty(Validator.Validate(Workflow([Node("d", "test.documents"), Node("j", "test.join")], ("d.documents", "j.parts"))));
    }

    [Fact]
    public void Validate_SecondLinkIntoASingleValueInput_ReportsFch4004()
    {
        var workflow = Workflow([Node("a", "test.source"), Node("b", "test.source"), Node("s", "test.sink")], ("a.text", "s.text"), ("b.text", "s.text"));

        var issue = Assert.Single(Validator.Validate(workflow));

        AssertIssue(issue, IssueCodes.TooManyLinks, IssueSeverity.Error, "links[1].to");
    }

    [Fact]
    public void Validate_SeveralLinksIntoAMultipleInput_AreValid()
    {
        var workflow = Workflow([Node("a", "test.source"), Node("b", "test.source"), Node("j", "test.join")], ("a.text", "j.parts"), ("b.text", "j.parts"));

        Assert.Empty(Validator.Validate(workflow));
    }

    [Fact]
    public void Validate_TwoWidgetCycle_ReportsFch4005WithTheRoute()
    {
        // R4.16: the route names the widgets by their labels (the type's name for a widget without one), and the advice suggests a frame.
        var workflow = Workflow([Node("u1", "test.upper") with { Label = "Shout" }, Node("u2", "test.upper")], ("u2.upper", "u1.text"), ("u1.upper", "u2.text"));

        var issue = Assert.Single(Validator.Validate(workflow));

        AssertIssue(issue, IssueCodes.Cycle, IssueSeverity.Error, "links[0]");
        Assert.Equal("The links form a loop: Shout → Upper → Shout.", issue.Message);
        Assert.Equal("Remove one link of the loop. To repeat steps, put them in a frame: add For Each or Repeat Until and drop the steps into it.", issue.Recommendation);
    }

    [Fact]
    public void Validate_WidgetLinkedToItself_IsACycle()
    {
        var issue = Assert.Single(Validator.Validate(Workflow([Node("u", "test.upper")], ("u.upper", "u.text"))));

        Assert.Equal("The links form a loop: Upper → Upper.", issue.Message);
    }

    [Fact]
    public void Validate_CycleWithWidgetsBeforeAndAfter_ListsOnlyTheCycle()
    {
        var workflow = Workflow(
            [Node("a", "test.source"), Node("j1", "test.join") with { Label = "First" }, Node("j2", "test.join") with { Label = "Second" }, Node("s", "test.sink")],
            ("a.text", "j1.parts"),
            ("j1.text", "j2.parts"),
            ("j2.text", "j1.parts"),
            ("j2.text", "s.text"));

        var issue = Assert.Single(Validator.Validate(workflow));

        AssertIssue(issue, IssueCodes.Cycle, IssueSeverity.Error, "links[1]");
        Assert.Equal("The links form a loop: First → Second → First.", issue.Message);
    }

    [Fact]
    public void Validate_WidgetOfANewerVersion_WarnsWithFch3012()
    {
        // R4.17: no version change is silent; a widget saved by a newer version than the catalog's is still read.
        var workflow = Workflow([Node("a", "test.source") with { Version = 3 }, Node("s", "test.sink")], ("a.text", "s.text"));

        var issue = Assert.Single(Validator.Validate(workflow));

        AssertIssue(issue, IssueCodes.WidgetNewerVersion, IssueSeverity.Warning, "widgets[0]");
        Assert.Equal("Widget \"a\" was saved by version 3 of Source; this server has version 1.", issue.Message);
        Assert.StartsWith("Update NeuRail", issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_WidgetOfTheCatalogsVersion_HasNoVersionWarning()
    {
        var workflow = Workflow([Node("a", "test.source") with { Version = 1 }, Node("s", "test.sink")], ("a.text", "s.text"));

        Assert.Empty(Validator.Validate(workflow));
    }

    [Fact]
    public void Validate_RequiredInputNotLinked_WarnsWithFch4006()
    {
        var issues = Validator.Validate(Workflow([Node("j", "test.join"), Node("s", "test.sink")]));

        var issue = Assert.Single(issues);
        AssertIssue(issue, IssueCodes.RequiredInputNotLinked, IssueSeverity.Warning, "widgets[1]");
        Assert.Equal("The input \"Text\" of widget \"s\" isn't linked.", issue.Message);
    }

    [Fact]
    public void Arguments_Null_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new WorkflowValidator(null!));
        Assert.Throws<ArgumentNullException>(() => Validator.Validate(null!));
    }

    private static void AssertIssue(ValidationIssue issue, string code, IssueSeverity severity, string path)
    {
        Assert.Equal(code, issue.Code);
        Assert.Equal(severity, issue.Severity);
        Assert.Equal(path, issue.Path);
        Assert.False(string.IsNullOrWhiteSpace(issue.Recommendation), $"{code} needs a recommendation.");
    }
}
