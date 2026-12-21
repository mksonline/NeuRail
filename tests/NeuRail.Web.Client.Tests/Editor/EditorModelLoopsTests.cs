using NeuRail.Core.Model;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>
/// Loops among the links (R4.16): the route a refused link would close, and a loop that came in through a template or a
/// file, marked on every widget and link of its route until it is fixed.
/// </summary>
public sealed class EditorModelLoopsTests
{
    private readonly EditorModel _model = new(TestWidgets.All);

    private static PortAddress At(string address) => PortAddress.TryParse(address, out var port) ? port : throw new ArgumentException(address);

    // a → b → c, with templates that take several links, so any of them can be linked back.
    private static WorkflowDocument Chain(params (string From, string To)[] extra) => new()
    {
        Id = "main",
        Name = "Main",
        Widgets = [Template("a", "First"), Template("b", null), Template("c", "Last"), Template("d", "Aside")],
        Links = [new Link("a.prompt", "b.input"), new Link("b.prompt", "c.input"), .. extra.Select(link => new Link(link.From, link.To))],
    };

    private static WidgetNode Template(string id, string? label) => new()
    {
        Id = id,
        Type = TestWidgets.PromptTemplate.TypeId,
        Version = 1,
        Position = new Position(0, 0),
        Label = label,
    };

    [Fact]
    public void CheckLink_ClosingALoop_NamesTheRouteByLabelsAndSuggestsAFrame()
    {
        _model.Load(Chain());

        var problem = _model.CheckLink(At("c.prompt"), At("a.input"));

        Assert.Equal(
            "This link would make a loop: First → Prompt Template → Last → First. To repeat steps, put them in a frame: add For Each or Repeat Until and drop the steps into it.",
            problem);
    }

    [Fact]
    public void LoopClosedBy_ALinkBack_GivesTheWidgetsAndLinksOfTheRoute()
    {
        _model.Load(Chain());

        var route = _model.LoopClosedBy(At("c.prompt"), At("a.input"))!;

        Assert.Equal(["a", "b", "c"], route.Widgets);
        Assert.Equal(["a.prompt>b.input", "b.prompt>c.input"], route.Links.Select(link => link.Key));
        Assert.Equal("First → Prompt Template → Last", _model.Describe(route, closed: false));
    }

    [Fact]
    public void LoopClosedBy_ALinkThatClosesNothing_IsNull()
    {
        _model.Load(Chain());

        Assert.Null(_model.LoopClosedBy(At("a.prompt"), At("c.input")));
        Assert.Null(_model.LoopClosedBy(At("d.prompt"), At("a.input")));
        Assert.Null(_model.CheckLink(At("d.prompt"), At("a.input")));
    }

    [Fact]
    public void Loops_WorkflowWithoutOne_MarksNothing()
    {
        _model.Load(Chain());

        Assert.Empty(_model.Loops().Routes);
        Assert.Empty(_model.Loops().Links);
        Assert.Same(_model.Loops(), _model.Loops());
        Assert.DoesNotContain(_model.Nodes.SelectMany(_model.IssuesOf), issue => issue.Code == IssueCodes.Cycle);
    }

    [Fact]
    public void Loops_LoopFromAFile_MarksEveryWidgetAndLinkOfItsRoute()
    {
        // The loop b → c → b came in through a template; a feeds it and d hangs off it, so neither is on it.
        _model.Load(Chain(("c.prompt", "b.input"), ("c.prompt", "d.input")));

        var loops = _model.Loops();

        Assert.Equal(["b", "c"], loops.Routes.Keys.Order());
        Assert.Equal(["b.prompt>c.input", "c.prompt>b.input"], loops.Links.Select(link => link.Key).Order());
        Assert.Equal(["b", "c"], loops.Routes["c"].Widgets);
    }

    [Fact]
    public void IssuesOf_WidgetOnALoop_HasFch4005WithTheRouteByLabels()
    {
        _model.Load(Chain(("c.prompt", "b.input")));

        var onLoop = Assert.Single(_model.IssuesOf(_model.Find("c")!), issue => issue.Code == IssueCodes.Cycle);
        var same = Assert.Single(_model.IssuesOf(_model.Find("b")!), issue => issue.Code == IssueCodes.Cycle);

        Assert.Equal(IssueSeverity.Error, onLoop.Severity);
        Assert.Equal("The links form a loop: Prompt Template → Last → Prompt Template.", onLoop.Message);
        Assert.Equal("Remove one link of the loop. " + EditorModel.LoopAdvice, onLoop.Recommendation);
        Assert.Equal(onLoop.Message, same.Message);
        Assert.DoesNotContain(_model.IssuesOf(_model.Find("a")!), issue => issue.Code == IssueCodes.Cycle);
    }

    [Fact]
    public void Loops_LoopFixed_IsNoLongerMarked()
    {
        _model.Load(Chain(("c.prompt", "b.input")));
        Assert.NotEmpty(_model.Loops().Routes);

        _model.RemoveLink(_model.Links.Single(link => link.Key == "c.prompt>b.input"));

        Assert.Empty(_model.Loops().Routes);
        Assert.Empty(_model.Loops().Links);
    }

    [Fact]
    public void Loops_WidgetLinkedToItself_IsALoopOfOne()
    {
        _model.Load(Chain(("d.prompt", "d.input")));

        var route = _model.Loops().Routes["d"];

        Assert.Equal(["d"], route.Widgets);
        Assert.Equal("Aside → Aside", _model.Describe(route));
    }

    [Fact]
    public void Loops_TwoLoopsThroughOneWidget_ShowTheShorterOnIt()
    {
        // a → b → c → a and b → d → b... d is on the short loop only; b is on both and shows the shorter one.
        _model.Load(Chain(("c.prompt", "a.input"), ("b.prompt", "d.input"), ("d.prompt", "b.input")));

        var loops = _model.Loops();

        Assert.Equal(["a", "b", "c", "d"], loops.Routes.Keys.Order());
        Assert.Equal(["b", "d"], loops.Routes["b"].Widgets);
        Assert.Equal(["a", "b", "c"], loops.Routes["a"].Widgets);
        Assert.Equal(5, loops.Links.Count);
    }

    [Fact]
    public void Loops_AfterLoadingAnotherWorkflow_AreFoundAgain()
    {
        _model.Load(Chain(("c.prompt", "b.input")));
        Assert.NotEmpty(_model.Loops().Routes);

        _model.Load(Chain());

        Assert.Empty(_model.Loops().Routes);
    }

    [Fact]
    public void OpenIssues_ALoop_IsListedOnceAndTheServersIsNotRepeated()
    {
        _model.Load(Chain(("c.prompt", "b.input")));
        var session = new EditorSession(_model, Guid.NewGuid());
        session.SetCheck(new CheckResultDto(
            [new CheckIssueDto(null, ValidationIssue.Error(IssueCodes.Cycle, "The links form a loop: Prompt Template → Last → Prompt Template.").AtPath("links[1]"))],
            new CostEstimateDto(0, 0, 0, 0, null),
            []));

        var loops = session.OpenIssues().Where(item => item.Issue.Code == IssueCodes.Cycle).ToList();

        Assert.Equal("b", Assert.Single(loops).WidgetId);
    }

    [Fact]
    public void OpenIssues_ServerLoopTheBrowserDoesNotMark_IsStillListed()
    {
        _model.Load(Chain());
        var session = new EditorSession(_model, Guid.NewGuid());
        session.SetCheck(new CheckResultDto(
            [new CheckIssueDto(null, ValidationIssue.Error(IssueCodes.Cycle, "The links inside the frame of For Each form a loop: A, B.").AtPath("links[1]"))],
            new CostEstimateDto(0, 0, 0, 0, null),
            []));

        Assert.Single(session.OpenIssues(), item => item.Issue.Code == IssueCodes.Cycle && item.WidgetId is null);
    }

    [Fact]
    public void Describe_NullRoute_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => _model.Describe(null!));
    }
}
