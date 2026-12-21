using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Validation;

/// <summary>The loop error reads the same on the server and in the editor, at a bounded length (R4.16, DEC-119).</summary>
public sealed class LoopIssueTests
{
    [Fact]
    public void Of_Route_NamesItAndAdvisesAFrame()
    {
        var issue = LoopIssue.Of(["Shout", "Upper", "Shout"]);

        Assert.Equal((IssueCodes.Cycle, IssueSeverity.Error), (issue.Code, issue.Severity));
        Assert.Equal("The links form a loop: Shout → Upper → Shout.", issue.Message);
        Assert.Equal($"Remove one link of the loop. {LoopIssue.FrameAdvice}", issue.Recommendation);
    }

    [Fact]
    public void RouteText_LongLabel_IsCut()
    {
        var text = LoopIssue.RouteText([new string('a', 200), "B"]);

        Assert.Equal($"{new string('a', LoopIssue.MaxLabelLength - 1)}… → B", text);
    }

    [Fact]
    public void RouteText_LabelAtTheLimit_IsKept()
    {
        var label = new string('a', LoopIssue.MaxLabelLength);

        Assert.Equal($"{label} → B", LoopIssue.RouteText([label, "B"]));
    }

    [Fact]
    public void RouteText_AsManyWidgetsAsItNames_NamesThemAll()
    {
        // Eight widgets and the first one again.
        var text = LoopIssue.RouteText(["1", "2", "3", "4", "5", "6", "7", "8", "1"]);

        Assert.Equal("1 → 2 → 3 → 4 → 5 → 6 → 7 → 8 → 1", text);
    }

    [Fact]
    public void RouteText_LongRoute_SumsUpTheMiddle()
    {
        var text = LoopIssue.RouteText([.. Enumerable.Range(1, 500).Select(number => $"W{number}"), "W1"]);

        Assert.Equal("W1 → W2 → W3 → W4 → W5 → W6 → W7 → … 493 more … → W1", text);
    }

    [Fact]
    public void Of_NoRoute_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => LoopIssue.Of(null!));
        Assert.Throws<ArgumentNullException>(() => LoopIssue.RouteText(null!));
    }
}
