using Flowchemy.Core.Model;
using Flowchemy.Web.Runs;

namespace Flowchemy.Web.Tests.Runs;

/// <summary>Check places each issue on the widget its path points into.</summary>
public sealed class RunChecksTests
{
    private static readonly WorkflowDocument Workflow = new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [new WidgetNode { Id = "a", Type = "t", Version = 1, Position = new Position(0, 0) }],
    };

    [Theory]
    [InlineData("widgets[0].properties.model", "a")]
    [InlineData("widgets[0]", "a")]
    [InlineData("widgets[1].properties.model", null)]
    [InlineData("widgets[x]", null)]
    [InlineData("widgets[]", null)]
    [InlineData("widgets[0", null)]
    [InlineData("links[0]", null)]
    [InlineData(null, null)]
    public void WidgetOf_Path_IsTheWidgetItPointsInto(string? path, string? expected)
    {
        Assert.Equal(expected, RunChecks.WidgetOf(Workflow, path));
    }
}
