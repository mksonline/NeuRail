using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Runs;

namespace NeuRail.Web.Tests.Runs;

/// <summary>Check places each issue on the widget, and the property, its path points into.</summary>
public sealed class RunChecksTests
{
    private static readonly WorkflowDocument Workflow = new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [new WidgetNode { Id = "a", Type = "t", Version = 1, Position = new Position(0, 0) }],
    };

    [Theory]
    [InlineData("widgets[0].properties.model", "a", "model")]
    [InlineData("widgets[0].properties.headers.accept", "a", "headers")]
    [InlineData("widgets[0].properties.fields[2].name", "a", "fields")]
    [InlineData("widgets[0].properties.", "a", null)]
    [InlineData("widgets[0].type", "a", null)]
    [InlineData("widgets[0]", "a", null)]
    [InlineData("widgets[1].properties.model", null, null)]
    [InlineData("widgets[x]", null, null)]
    [InlineData("widgets[]", null, null)]
    [InlineData("widgets[0", null, null)]
    [InlineData("links[0]", null, null)]
    [InlineData(null, null, null)]
    public void WidgetOf_Path_IsTheWidgetAndPropertyItPointsInto(string? path, string? widget, string? property)
    {
        Assert.Equal(new IssueTarget(widget, property), RunChecks.WidgetOf(Workflow, path));
    }
}
