using Bunit;
using NeuRail.Core.Model;
using NeuRail.Core.Validation;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>What a click on an issue opens (R7.12, DEC-146): the field, the port, the link or the frame it is about.</summary>
public sealed class ShowIssueTests : ClientTestContext
{
    private readonly EditorModel _model = new(TestWidgets.All);
    private readonly EditorSession _session;

    public ShowIssueTests()
    {
        _session = new EditorSession(_model, Guid.NewGuid());
        _model.Load(new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [Node("in", TestWidgets.TextInput.TypeId), Node("llm", "flowchemy.llm-chat"), Node("sink", TestWidgets.DocumentSink.TypeId)],
            Links = [new Link("in.text", "llm.prompt"), new Link("in.text", "sink.documents")],
        });
    }

    [Fact]
    public void Show_ABasicField_SelectsTheWidgetAndMarksTheField()
    {
        var cut = RenderCard("llm");

        cut.InvokeAsync(() => _session.Show(new IssueTarget { WidgetId = "llm", Property = "model" }));
        cut.Render();

        Assert.Equal(("llm", EditorView.Designer), (_session.Selected, _session.View));
        Assert.Contains("shown", cut.Find("[data-field=model]").ClassName, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("[data-field=systemPrompt]"));

        cut.InvokeAsync(() => _session.Selected = "in");
        cut.Render();
        Assert.Null(_session.Shown);
        Assert.Empty(cut.FindAll(".shown"));
    }

    [Fact]
    public void Show_AnAdvancedField_OpensTheExpertViewAndItsPart()
    {
        var cut = RenderCard("llm");

        cut.InvokeAsync(() => _session.Show(new IssueTarget { WidgetId = "llm", Property = "systemPrompt" }));
        cut.Render();

        Assert.Equal(EditorView.Expert, _session.View);
        Assert.Contains("shown", cut.Find("[data-field=systemPrompt]").ClassName, StringComparison.Ordinal);
    }

    [Fact]
    public void Port_WithAnIssue_ShowsItsLevelAndAClickMarksIt()
    {
        var cut = RenderCard("sink");

        Assert.Contains("\"in.text\" sends text, but \"sink.documents\" takes documents.", cut.Find(".port-issue").GetAttribute("aria-label"), StringComparison.Ordinal);

        cut.InvokeAsync(() => _session.Show(new IssueTarget { WidgetId = "sink", Port = "documents" }));
        cut.Render();
        Assert.Contains("port-row shown", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void TerminalLine_OfAnIssue_OpensItsPlaceAndTheStep()
    {
        var target = new IssueTarget { WidgetId = "llm", Property = "model" };
        var step = string.Empty;
        var cut = Render<TerminalLine>(p => p
            .Add(line => line.Entry, new ConsoleEntry(1, "llm", RunLevel.Error, "FCH3004: \"Model\" is required.") { Kind = LineKind.Issue, Target = target })
            .Add(line => line.OnShowStep, id => step = id).AddCascadingValue(_session));

        cut.Find("button.link").Click();

        Assert.Equal(("llm", target, 1), (step, _session.Shown, _session.Showings));
    }

    [Fact]
    public void TerminalLine_OfALinkAlone_StillOpensIt()
    {
        var link = new IssueTarget { Link = new Link("gone.text", "llm.prompt") };
        var cut = Render<TerminalLine>(p => p
            .Add(line => line.Entry, new ConsoleEntry(1, null, RunLevel.Error, "FCH4001: Gone.") { Kind = LineKind.Issue, Target = link }).AddCascadingValue(_session));

        cut.Find("button.link").Click();

        Assert.Same(link, _session.Shown);
        Assert.Null(_session.Selected);
    }

    [Fact]
    public void Canvas_MarksTheLinkOrTheFrame()
    {
        _model.Load(new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [Node("in", TestWidgets.TextInput.TypeId), Node("sink", TestWidgets.DocumentSink.TypeId), Node("out", TestWidgets.TextOutput.TypeId)],
            Links = [new Link("in.text", "sink.documents"), new Link("in.text", "out.text")],
            Frames = [new Frame { Id = "frame-1", Owner = "in", Position = new Position(0, 0), Size = new CanvasSize(600, 400) }],
        });
        var cut = Render<WorkflowCanvas>(parameters => parameters.AddCascadingValue(_session));

        cut.InvokeAsync(() => _session.Show(new IssueTarget { WidgetId = "sink", Port = "documents", Link = new Link("in.text", "sink.documents") }));
        cut.Render();
        Assert.Equal(["in.text>sink.documents"], cut.FindAll("g.link.shown").Select(link => link.GetAttribute("data-link")));

        cut.InvokeAsync(() => _session.Show(new IssueTarget { Frame = "frame-1" }));
        cut.Render();
        Assert.Contains("shown", cut.Find("[data-frame='frame-1']").ClassName, StringComparison.Ordinal);
        Assert.Empty(cut.FindAll("g.link.shown"));
    }

    private IRenderedComponent<NodeCard> RenderCard(string id) => Render<NodeCard>(parameters => parameters
        .Add(card => card.Node, _model.Find(id)!).AddCascadingValue(_session));

    private static WidgetNode Node(string id, string type) => new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0) };
}
