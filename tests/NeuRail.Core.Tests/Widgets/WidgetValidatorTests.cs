using NeuRail.Core.Tests.SampleWidgets;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;

namespace NeuRail.Core.Tests.Widgets;

public sealed class WidgetValidatorTests
{
    [Fact]
    public void Validate_Defaults_FindsNothing()
    {
        Assert.Empty(WidgetValidator.Validate(new EverythingWidget()));
        Assert.Empty(WidgetValidator.Validate(new LimitsWidget()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Validate_RequiredTextBlank_ReportsFch3004(string? notes)
    {
        var issue = Assert.Single(WidgetValidator.Validate(new LimitsWidget { Notes = notes! }));

        Assert.Equal(IssueCodes.RequiredPropertyMissing, issue.Code);
        Assert.Equal("notes", issue.Path);
        Assert.Equal("\"Notes\" is required.", issue.Message);
    }

    [Fact]
    public void Validate_RequiredReferencesEmpty_ReportsEachOne()
    {
        var limits = WidgetValidator.Validate(new LimitsWidget { Source = default, Tags = new Dictionary<string, string>() });
        var everything = WidgetValidator.Validate(new EverythingWidget { Credential = new CredentialRef("  ") });

        string[] limitPaths = ["tags", "source"];
        Assert.Equal(limitPaths, limits.Select(issue => issue.Path));
        Assert.All(limits, issue => Assert.Equal(IssueCodes.RequiredPropertyMissing, issue.Code));
        Assert.Equal("credential", Assert.Single(everything).Path);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void Validate_CountOutOfRange_ReportsFch3003WithTheRange(int count)
    {
        var issue = Assert.Single(WidgetValidator.Validate(new EverythingWidget { Count = count }));

        Assert.Equal(IssueCodes.InvalidPropertyValue, issue.Code);
        Assert.Equal("count", issue.Path);
        Assert.Equal("\"Count\" must be a number from 1 to 10.", issue.Message);
    }

    [Fact]
    public void Validate_OneSidedRanges_DescribeTheirLimit()
    {
        var issues = WidgetValidator.Validate(new LimitsWidget { AtLeastOne = 0, AtMostTen = 10.5 });

        string[] messages = ["\"At least one\" must be at least 1.", "\"At most ten\" must be at most 10."];
        Assert.Equal(messages, issues.Select(issue => issue.Message));
    }

    [Fact]
    public void Validate_FractionalLimit_UsesInvariantDigits()
    {
        var issue = Assert.Single(WidgetValidator.Validate(new EverythingWidget { Temperature = 2.5 }));

        Assert.Equal("\"Temperature\" must be a number from 0 to 2.", issue.Message);
    }

    [Fact]
    public void Validate_UnsetNullableNumber_IsSkipped()
    {
        Assert.Empty(WidgetValidator.Validate(new EverythingWidget { Limit = null }));
    }

    [Fact]
    public void Validate_WidgetRules_AreIncluded()
    {
        var issue = Assert.Single(WidgetValidator.Validate(new ValidatingWidget()));

        Assert.Equal("FCH3006", issue.Code);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal("template", issue.Path);
    }

    [Fact]
    public void Validate_NullWidget_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => WidgetValidator.Validate(null!));
    }
}
