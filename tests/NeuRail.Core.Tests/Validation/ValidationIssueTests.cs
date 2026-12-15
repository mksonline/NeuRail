using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Validation;

public sealed class ValidationIssueTests
{
    [Fact]
    public void Error_WithRecommendation_SetsEveryField()
    {
        var issue = ValidationIssue.Error("FCH9999", "Something broke.", "Fix it.");

        Assert.Equal("FCH9999", issue.Code);
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal("Something broke.", issue.Message);
        Assert.Equal("Fix it.", issue.Recommendation);
        Assert.Null(issue.Path);
        Assert.Null(issue.Line);
        Assert.Null(issue.Column);
    }

    [Fact]
    public void Warning_WithoutRecommendation_IsAWarning()
    {
        var issue = ValidationIssue.Warning("FCH9998", "Odd.");

        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Null(issue.Recommendation);
    }

    [Fact]
    public void Info_Always_IsInformation()
    {
        Assert.Equal(IssueSeverity.Info, ValidationIssue.Info("FCH9997", "Note.").Severity);
    }
}
