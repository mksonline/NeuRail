using System.Text.Json;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Validation;

/// <summary>What an issue is about (R7.12, DEC-146), read from its path or given by the rule that found it.</summary>
public sealed class IssueTargetTests
{
    private static readonly WorkflowDocument Workflow = new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [Widget("a"), Widget("each"), Widget("b")],
        Links = [new Link("a.text", "b.input") { Name = "tone" }, new Link("gone.text", "b.input"), new Link("a", "b")],
        Frames = [new Frame { Id = "frame-1", Owner = "each", Position = new Position(0, 0), Size = new CanvasSize(400, 300), Widgets = ["b", "gone"] }],
    };

    [Theory]
    [InlineData("widgets[0].properties.model", "a", "model")]
    [InlineData("widgets[0].properties.headers.accept", "a", "headers")]
    [InlineData("widgets[0].properties.fields[2].name", "a", "fields")]
    [InlineData("widgets[0].properties.", "a", null)]
    [InlineData("widgets[0].type", "a", null)]
    [InlineData("widgets[0]", "a", null)]
    public void Of_APathIntoAWidget_IsTheWidgetAndItsProperty(string path, string widget, string? property)
    {
        Assert.Equal(new IssueTarget { WidgetId = widget, Property = property }, IssueTarget.Of(Workflow, path));
    }

    [Theory]
    [InlineData("widgets[3].properties.model")]
    [InlineData("widgets[x]")]
    [InlineData("widgets[-1]")]
    [InlineData("widgets[]")]
    [InlineData("widgets[0")]
    [InlineData("widgets")]
    [InlineData("links[9]")]
    [InlineData("frames[1]")]
    [InlineData("name")]
    [InlineData(null)]
    public void Of_APathToNothingOnTheCanvas_IsNull(string? path)
    {
        Assert.Null(IssueTarget.Of(Workflow, path));
        Assert.Null(IssueTarget.Of(new WorkflowDocument { Id = "main", Name = "Main" }, path));
    }

    [Fact]
    public void Of_ALink_IsTheLinkAtThePortItGoesInto()
    {
        Assert.Equal(new IssueTarget { WidgetId = "b", Port = "input", Link = Workflow.Links[0] }, IssueTarget.Of(Workflow, "links[0]"));
        Assert.Equal(new IssueTarget { WidgetId = "b", Port = "input", Link = Workflow.Links[0] }, IssueTarget.Of(Workflow, "links[0].to"));
        Assert.Equal(new IssueTarget { WidgetId = "a", Port = "text", Link = Workflow.Links[0] }, IssueTarget.Of(Workflow, "links[0].from"));

        // An end that names no widget, or can't be read, leaves the link alone.
        Assert.Equal(new IssueTarget { Link = Workflow.Links[1] }, IssueTarget.Of(Workflow, "links[1].from"));
        Assert.Equal(new IssueTarget { Link = Workflow.Links[2] }, IssueTarget.Of(Workflow, "links[2]"));
    }

    [Fact]
    public void Of_AFrame_IsTheFrameOnItsOwnersCardOrTheMembers()
    {
        Assert.Equal(new IssueTarget { WidgetId = "each", Frame = "frame-1" }, IssueTarget.Of(Workflow, "frames[0].owner"));
        Assert.Equal(new IssueTarget { WidgetId = "b", Frame = "frame-1" }, IssueTarget.Of(Workflow, "frames[0].widgets[0]"));
        Assert.Equal(new IssueTarget { Frame = "frame-1" }, IssueTarget.Of(Workflow, "frames[0].widgets[1]"));
    }

    [Fact]
    public void In_AnIssueWithATarget_KeepsIt()
    {
        var issue = ValidationIssue.Error("x", "m").AtPath("widgets[0].properties.model");

        Assert.Equal("model", issue.In(Workflow).Target?.Property);
        Assert.Equal("b", issue.On("b").In(Workflow).Target?.WidgetId);
        Assert.Null(issue.On(null).Target);
    }

    [Fact]
    public void Issue_RoundTripsWithItsTargetAndWritesNoneWhenThereIsNone()
    {
        var issue = ValidationIssue.Error("x", "m", "r").AtPath("links[0]").In(Workflow);

        Assert.Equal(issue, JsonSerializer.Deserialize<ValidationIssue>(JsonSerializer.Serialize(issue, JsonSerializerOptions.Web), JsonSerializerOptions.Web));
        Assert.DoesNotContain("target", JsonSerializer.Serialize(ValidationIssue.Error("x", "m"), JsonSerializerOptions.Web), StringComparison.Ordinal);
    }

    private static WidgetNode Widget(string id) => new() { Id = id, Type = "t", Version = 1, Position = new Position(0, 0) };
}
