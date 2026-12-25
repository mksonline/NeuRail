using NeuRail.Core.Validation;

namespace NeuRail.Core.Tests.Validation;

/// <summary>The loops among links (FCH4005, R7.13): one search for the canvas and the server's check.</summary>
public sealed class WorkflowLoopsTests
{
    [Theory]
    [InlineData("a>b b>c", "", "")]
    [InlineData("a>a", "", "a:0")]
    [InlineData("b>c c>b a>b", "", "b,c:0,1")]
    [InlineData("a>b b>c c>a", "", "a,b,c:0,1,2")]
    [InlineData("a>b b>gone gone>a", "", "")] // A link to a widget that isn't there joins nothing.
    [InlineData("each>a a>b b>each", "each=a,b", "")] // A frame's own way in and out.
    [InlineData("each>a a>b b>a b>each", "each=a,b", "a,b:1,2")]
    [InlineData("each>c c>a a>each", "each=a", "c,each:1,0")]
    [InlineData("each>c c>each a>b b>a", "each=a,b", "c,each:1,0 a,b:2,3")] // Outside first, then inside the frame.
    [InlineData("a>each each>a", "each=a,other other=each", "a,each:0,1")] // Frames don't nest: the outer one counts.
    public void First_FindsOneLoopOutsideAndOneInEachFrame(string links, string frames, string expected)
    {
        Assert.Equal(expected, string.Join(' ', Loops(links, frames).First().Select(Text)));
    }

    [Fact]
    public void All_WidgetsOnSeveralLoops_ShowTheShortest()
    {
        var (loops, links) = Loops("a>b b>c c>a b>d d>b c>e", "").All();

        Assert.Equal(["a", "b", "c", "d"], loops.Keys.Order());
        Assert.Equal("b,d:3,4", Text(loops["b"]));
        Assert.Equal("a,b,c:0,1,2", Text(loops["c"]));
        Assert.Equal([0, 1, 2, 3, 4], links.Order());
    }

    [Fact]
    public void ClosedBy_IsTheWayBackThroughFramesToo()
    {
        var loops = Loops("a>b b>c each>c", "each=d");

        Assert.Equal("a,b,c:0,1", Text(loops.ClosedBy("c", "a")!));
        Assert.Equal("each,c:2", Text(loops.ClosedBy("c", "d")!));
        Assert.Null(loops.ClosedBy("a", "c"));
        Assert.Null(loops.ClosedBy("d", "each"));
        Assert.Null(loops.ClosedBy("a", "gone"));
    }

    [Fact]
    public void Search_AThousandWidgetsInARow_StaysQuick()
    {
        var ids = Enumerable.Range(0, 1000).Select(i => $"w{i}").ToList();
        var links = Enumerable.Range(0, 999).Select(i => (ids[i], ids[i + 1])).ToList();

        Assert.Empty(new WorkflowLoops(ids, links, []).First());
        Assert.Equal(1000, Assert.Single(new WorkflowLoops(ids, [.. links, (ids[999], ids[0])], []).First()).Widgets.Count);
    }

    private static string Text(WorkflowLoop loop) => $"{string.Join(',', loop.Widgets)}:{string.Join(',', loop.Links)}";

    // "a>b" is a link; "each=a,b" a frame with its members.
    private static WorkflowLoops Loops(string links, string frames) => new(
        ["a", "b", "c", "d", "e", "each", "other"],
        links.Split(' ').Select(link => link.Split('>')).Select(ends => (ends[0], ends[1])),
        frames.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(frame => frame.Split('=')).Select(parts => (parts[0], parts[1].Split(',').AsEnumerable())));
}
