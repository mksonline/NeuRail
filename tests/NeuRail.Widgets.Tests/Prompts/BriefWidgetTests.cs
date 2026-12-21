using NeuRail.Core.Descriptors;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Prompts;

namespace NeuRail.Widgets.Tests.Prompts;

/// <summary>Brief, Prompt Template's successor (R1.52): the same placeholders, plus earlier versions of its text.</summary>
public sealed class BriefWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_InputAndVariables_FillsThePlaceholders()
    {
        var harness = new WidgetTestHarness<BriefWidget>(w =>
        {
            w.Brief = "Explain {input} to {who}.";
            w.Variables = new() { ["who"] = "new hires" };
        }).WithInput(w => w.Input, "expenses");

        await harness.RunAsync(Token);

        Assert.Equal("Explain expenses to new hires.", harness.Output(w => w.Prompt));
    }

    [Fact]
    public async Task Execute_InputPlaceholderWithNothingLinked_SaysToLinkOrRemoveIt()
    {
        var harness = new WidgetTestHarness<BriefWidget>(w => w.Brief = "Explain {input}.");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The brief uses {input}, but nothing is linked to Input.", exception.Message);
        Assert.Equal("Link a widget to Input, or remove {input} from the brief.", exception.Recommendation);
    }

    [Fact]
    public void Validate_PlaceholderWithoutValue_PointsAtTheBrief()
    {
        var widget = new BriefWidget { Brief = "Hello {who}" };

        var issue = Assert.Single(widget.Validate());

        Assert.Equal(IssueCodes.PlaceholderWithoutValue, issue.Code);
        Assert.Contains("remove it from the brief", issue.Recommendation, StringComparison.Ordinal);
    }

    [Fact]
    public void Descriptor_Always_PutsTheBriefFirstAndKeepsVersionsAdvanced()
    {
        var descriptor = WidgetDescriptor.Create<BriefWidget>();

        Assert.Equal(("flowchemy.brief", "Brief", "Prompts"), (descriptor.TypeId, descriptor.Name, descriptor.Category));
        Assert.Collection(
            descriptor.Properties,
            brief => Assert.Equal(("brief", Editors.MultilineText, true), (brief.Id, brief.Editor, brief.Required)),
            variables => Assert.Equal(("variables", Editors.KeyValue, PropertyGroup.Advanced), (variables.Id, variables.Editor, variables.Group)),
            versions => Assert.Equal(("versions", Editors.Versions, PropertyGroup.Advanced), (versions.Id, versions.Editor, versions.Group)));
    }

    [Fact]
    public void Widget_WithBriefVariablesAndVersions_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<BriefWidget>(w =>
        {
            w.Brief = "Explain {input}.";
            w.Variables = new() { ["tone"] = "friendly" };
            w.Versions = new() { ["1"] = "Explain it.", ["2"] = "Explain {input}." };
        });
}
