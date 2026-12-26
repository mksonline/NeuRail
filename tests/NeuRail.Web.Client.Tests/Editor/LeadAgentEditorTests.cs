using Bunit;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>A lead and its helpers on the screen (R7.10, DEC-145): the frame's words, the drawn links, and who did what.</summary>
public sealed class LeadAgentEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new([.. TestWidgets.All, TestWidgets.ForEach, TestWidgets.Agent, TestWidgets.Hub, TestWidgets.Lead]);
    private readonly EditorSession _session;
    private readonly EditorNode _lead;
    private readonly EditorNode _clerk;
    private readonly EditorNode _writer;

    public LeadAgentEditorTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _lead = _model.AddNode("flowchemy.lead-agent", 0, 0);
        _clerk = _model.AddNode("flowchemy.agent", 360, 48);
        _writer = _model.AddNode("flowchemy.agent", 696, 48);
        _model.SetLabel(_lead.Id, "Boss");
        _model.SetLabel(_clerk.Id, "Order clerk");
        _model.SetLabel(_writer.Id, "Note writer");
    }

    private string[] Links => [.. _model.Links.Select(link => $"{link.From}>{link.To}")];

    private string[] LinksOf(EditorNode helper) => [$"{_lead.Id}.toHelpers>{helper.Id}.question", $"{helper.Id}.answer>{_lead.Id}.fromHelpers"];

    [Fact]
    public void AddNode_AnAgentIntoTheFrame_DrawsItsTwoLinks()
    {
        Assert.Equal([_clerk.Id, _writer.Id], _model.Frames[0].Members);
        Assert.Equal([.. LinksOf(_clerk), .. LinksOf(_writer)], Links);
        Assert.True(_model.Loops().Routes.Count == 0);
    }

    [Fact]
    public void AddNode_AHubIntoTheFrame_GetsTheTaskAsItsBriefAndGivesItsAnswer()
    {
        // DEC-173: a Hub requires no input, so the task goes to its first text input; its result is its Answer, not what it links.
        var hub = _model.AddNode("flowchemy.hub", 360, 240);

        Assert.Contains(hub.Id, _model.Frames[0].Members);
        Assert.Equal(
            [$"{_lead.Id}.toHelpers>{hub.Id}.brief", $"{hub.Id}.answer>{_lead.Id}.fromHelpers"],
            Links.Where(link => link.Contains(hub.Id, StringComparison.Ordinal)));
    }

    [Fact]
    public void MoveNode_OutAndBackIn_RemovesAndDrawsTheLinksInOneChange()
    {
        var changes = 0;
        _model.Changed += () => changes++;

        _model.MoveNode(_clerk.Id, 0, 960);
        Assert.Equal(LinksOf(_writer), Links);
        _model.MoveNode(_clerk.Id, 360, 72);

        Assert.Equal([.. LinksOf(_writer), .. LinksOf(_clerk)], Links);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void MoveNode_WithALinkOfYourOwn_KeepsIt()
    {
        var input = _model.AddNode("flowchemy.text-input", 0, 960);
        _model.MoveNode(_clerk.Id, 0, 1200);
        Assert.Null(_model.Connect(new PortAddress(input.Id, "text"), new PortAddress(_clerk.Id, "question")));

        _model.MoveNode(_clerk.Id, 360, 72);

        Assert.Equal(input.Id, Assert.Single(_model.LinksInto(_clerk.Id, "question")).From.WidgetId);
    }

    [Fact]
    public void AddNode_AnotherWidgetOrAnotherFrame_DrawsNothing()
    {
        var before = Links;
        _model.AddNode("flowchemy.prompt-template", 360, 240);
        _model.AddNode("flowchemy.for-each", 0, 960);
        _model.AddNode("flowchemy.agent", 360, 1008);

        Assert.Equal(before, Links);
    }

    [Fact]
    public void Load_AFrameWithoutLinks_LeavesItAsItIs()
    {
        var document = _model.ToDocument();

        _model.Load(document with { Links = [] });

        Assert.Empty(_model.Links);
        Assert.Equal(2, _model.Frames[0].Members.Count);
    }

    [Fact]
    public void Canvas_Frame_SaysWhatItIs()
    {
        _model.AddNode("flowchemy.for-each", 0, 960);

        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(_session));

        var headers = cut.FindAll(".frame-header");
        Assert.Equal(["Boss: it asks these helpers when it needs them", "For Each: these widgets run once per item"], headers.Select(header => header.TextContent));
        Assert.Contains("Drop a helper, such as a Hub, in the frame.", headers[0].GetAttribute("title"), StringComparison.Ordinal);
    }

    // The clerk gets tasks 1 and 3, the writer task 2, which it asks about.
    private void Run(bool toTheEnd = true)
    {
        var run = _session.Run;
        run.Start(null);
        run.Apply(new WidgetStarted(_lead.Id));
        Task(0, _clerk, new ModelUsage(1000, 200));
        run.Apply(new IterationStarted("frame-1", 1) { WidgetId = _writer.Id });
        run.Apply(new WidgetStarted(_writer.Id));
        run.Apply(new ApprovalRequested(_writer.Id, "q", "add_note", new Dictionary<string, string>()) { Item = 1 });
        if (!toTheEnd)
        {
            return;
        }

        run.Apply(new ApprovalAnswered(_writer.Id, "q", ApprovalAnswer.Refused));
        run.Apply(new WidgetFailed(_writer.Id, "It broke.", null));
        run.Apply(new IterationCompleted("frame-1", 1, RunStatus.Failed));
        Task(2, _clerk, new ModelUsage(1000, 110));
        run.Apply(new WidgetSucceeded(_lead.Id, [], 10) { Usage = new ModelUsage(1500, 500) });
        run.Apply(new RunCompleted(RunStatus.Succeeded, [], 10));

        void Task(int index, EditorNode helper, ModelUsage usage)
        {
            run.Apply(new IterationStarted("frame-1", index) { WidgetId = helper.Id });
            run.Apply(new WidgetStarted(helper.Id));
            run.Apply(new ToolCallReported(helper.Id, new ToolCallEntry($"{index}", "find_order", ToolCallState.Started)));
            run.Apply(new WidgetSucceeded(helper.Id, [], 20) { Usage = usage });
            run.Apply(new IterationCompleted("frame-1", index, RunStatus.Succeeded));
        }
    }

    [Fact]
    public void Run_Tasks_AreNamedInTheTerminalAndOnTheTimeline()
    {
        Run();

        var lines = _session.Run.Console.Where(line => line.Kind == LineKind.Item).Select(line => line.Text);
        Assert.Equal(
            [
                "Boss: task 1 goes to Order clerk.", "Boss: task 1 finished.", "Boss: task 2 goes to Note writer.", "Boss: task 2 failed.",
                "Boss: task 3 goes to Order clerk.", "Boss: task 3 finished.",
            ],
            lines);
        Assert.Equal([(true, 0), (true, 1), (true, 2), (false, null)], _session.Run.Timeline.Select(entry => (entry.IsTask, entry.Item)));
    }

    [Fact]
    public void Cards_AfterARun_SayWhoDidHowMuch()
    {
        Run();

        Assert.Equal("3 tasks · 4,310 tokens", Card(_lead).Find(".tally").TextContent);
        Assert.Equal("2 tasks · 2 calls · 2,310 tokens", Card(_clerk).Find(".tally").TextContent);
        Assert.Equal("1 task", Card(_writer).Find(".tally").TextContent);
        Assert.Null(_session.Run.TallyOf("another"));
    }

    [Fact]
    public void Question_OfAHelper_SaysForWhichTask()
    {
        Run(toTheEnd: false);

        Assert.Contains("For task 2.", Card(_writer).Find(".approval").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Task 1 to Order clerk · Succeeded|Task 2 to Note writer · Failed|Task 3 to Order clerk · Succeeded")]
    [InlineData(false, "Task 1 · Succeeded in 20 ms|Task 3 · Succeeded in 20 ms")]
    public void Inspector_ALeadOrAHelper_ListsItsTasks(bool lead, string expected)
    {
        Run();
        _session.Selected = lead ? _lead.Id : _clerk.Id;

        var cut = Render<StepInspector>(parameters => parameters.Add(inspector => inspector.Tab, StepInspector.StepTab).AddCascadingValue(_session));

        Assert.Equal(expected.Split('|'), cut.FindAll("#step-items li").Select(item => string.Join(' ', item.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
    }

    private IRenderedComponent<NodeCard> Card(EditorNode node) => Render<NodeCard>(parameters => parameters.Add(card => card.Node, node).AddCascadingValue(_session));
}
