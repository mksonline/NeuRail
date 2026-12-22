using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>One list of a widget's issues from the browser, the server's Check and a refused run (R4.13).</summary>
public sealed class EditorIssuesTests
{
    private static readonly ValidationIssue Required =
        ValidationIssue.Error(IssueCodes.RequiredPropertyMissing, "\"Model\" is required.", "Set it in the widget, or under \"model\" in the file.").AtPath("model");

    [Fact]
    public void Merge_ServerRepeatsTheBrowsersIssue_ShowsItOnce()
    {
        var server = new CheckIssueDto("llm", Required.AtPath("widgets[1].properties.model")) { Property = "model" };

        var merged = EditorIssues.Merge("llm", [Required], [server], []);

        Assert.Same(server, Assert.Single(merged));
    }

    [Fact]
    public void Merge_SameCodeOnTheSameProperty_KeepsTheServersWording()
    {
        var browser = ValidationIssue.Error(IssueCodes.VariableNotFound, "Path refers to the variable Nobody, which doesn't exist.").AtPath("path");
        var server = new CheckIssueDto("a", ValidationIssue.Error(IssueCodes.VariableNotFound, "The variable \"Nobody\" doesn't exist.", "Add it on the Variables page.")) { Property = "path" };

        var merged = EditorIssues.Merge("a", [browser], [server], []);

        Assert.Equal("The variable \"Nobody\" doesn't exist.", Assert.Single(merged).Issue.Message);
    }

    [Fact]
    public void Merge_DifferentProblems_KeepsEachErrorsFirst()
    {
        var warning = new CheckIssueDto("a", ValidationIssue.Warning(IssueCodes.SecretInProperty, "A value looks like a secret.")) { Property = "headers" };
        var other = new CheckIssueDto("b", ValidationIssue.Error(IssueCodes.CredentialNotFound, "Not this widget's."));
        var refused = new RunIssue("a", ValidationIssue.Error(IssueCodes.ConfidentialToExternal, "Confidential content would leave.")) { Property = "credential" };

        var merged = EditorIssues.Merge("a", [Required], [warning, other], [refused]);

        Assert.Equal(
            [(IssueCodes.ConfidentialToExternal, "credential"), (IssueCodes.RequiredPropertyMissing, "model"), (IssueCodes.SecretInProperty, "headers")],
            merged.Select(item => (item.Issue.Code, item.Property)));
        Assert.All(merged, item => Assert.Equal("a", item.WidgetId));
    }

    [Fact]
    public void Merge_RefusedRunRepeatsTheCheck_ShowsItOnce()
    {
        var issue = ValidationIssue.Error(IssueCodes.CredentialNotFound, "The credential \"x\" doesn't exist.");

        var merged = EditorIssues.Merge("a", [], [new CheckIssueDto("a", issue) { Property = "credential" }], [new RunIssue("a", issue) { Property = "credential" }]);

        Assert.Single(merged);
    }

    [Theory]
    [InlineData(new[] { IssueSeverity.Info, IssueSeverity.Error, IssueSeverity.Warning }, IssueSeverity.Error)]
    [InlineData(new[] { IssueSeverity.Info, IssueSeverity.Warning }, IssueSeverity.Warning)]
    [InlineData(new[] { IssueSeverity.Info }, IssueSeverity.Info)]
    public void Highest_Issues_IsTheMostSerious(IssueSeverity[] severities, IssueSeverity expected)
    {
        var issues = severities.Select(severity => new CheckIssueDto("a", new ValidationIssue("FCH0000", severity, "m")));

        Assert.Equal(expected, EditorIssues.Highest(issues));
        Assert.Null(EditorIssues.Highest([]));
    }

    [Fact]
    public void Text_Issue_HasTheMessageTheAdviceAndTheCode()
    {
        Assert.Equal("\"Model\" is required. Set it in the widget, or under \"model\" in the file. (FCH3004)", EditorIssues.Text(Required));
        Assert.Equal("Bad. (FCH3003)", EditorIssues.Text(ValidationIssue.Error(IssueCodes.InvalidPropertyValue, "Bad.")));
        Assert.Null(EditorIssues.Text([new CheckIssueDto("a", Required)], IssueSeverity.Warning));
        Assert.Contains("(FCH3004)", EditorIssues.Text([new CheckIssueDto("a", Required)], IssueSeverity.Error), StringComparison.Ordinal);
    }
}
