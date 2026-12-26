using Bunit;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Collapsed cards (R9.16): what stays, what goes, and when one opens by itself.</summary>
public sealed class CollapsedCardTests : ClientTestContext
{
    private readonly EditorModel _model = new(TestWidgets.All);
    private readonly EditorSession _session;

    public CollapsedCardTests()
    {
        _model.Load(new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets =
            [
                new WidgetNode { Id = "in", Type = "flowchemy.text-input", Version = 1, Position = new Position(0, 0), Collapsed = true },
                new WidgetNode { Id = "llm", Type = "flowchemy.llm-chat", Version = 1, Label = "Answer", Position = new Position(400, 0) },
            ],
            Links = [new Link("in.text", "llm.prompt")],
        });
        _session = new EditorSession(_model, Guid.NewGuid());
    }

    [Fact]
    public void Toggle_AnExpandedCard_KeepsNamePortsAndProblemsAndHidesTheRest()
    {
        var cut = Card("llm");
        var ports = Ports(cut);
        Assert.NotEmpty(cut.FindAll(".section-title"));
        Assert.Equal("true", cut.Find(".fold").GetAttribute("aria-expanded"));

        cut.On(".fold", each => each.Click());

        Assert.Equal("false", cut.Find(".fold").GetAttribute("aria-expanded"));
        Assert.Equal("Settings of Answer", cut.Find(".fold").GetAttribute("aria-label"));
        Assert.Equal(ports, Ports(cut));
        Assert.Contains("Answer", cut.Find(".label").TextContent, StringComparison.Ordinal);
        Assert.NotEmpty(cut.FindAll(".issues-badge"));
        Assert.Empty(cut.FindAll(".section-title"));
        Assert.Empty(cut.FindAll("input, textarea"));

        cut.On(".fold", each => each.Click());
        Assert.NotEmpty(cut.FindAll(".section-title"));
    }

    [Fact]
    public void Card_ThatAsksForApproval_OpensByItselfAndFoldsAgainAfter()
    {
        _model.SetCollapsed("llm", true);
        var cut = Card("llm");
        Assert.Contains("folded", cut.Find(".card").ClassName, StringComparison.Ordinal);

        _session.Run.Start(null);
        _session.Run.Apply(new RunStarted("run", "main"));
        _session.Run.Apply(new WidgetStarted("llm"));
        _session.Run.Apply(new ApprovalRequested("llm", "q1", "add_note", new Dictionary<string, string>()));
        cut = Card("llm");

        Assert.DoesNotContain("folded", cut.Find(".card").ClassName!, StringComparison.Ordinal);
        Assert.True(cut.Find(".fold").HasAttribute("disabled"));

        // Answered: the card is as the user left it.
        _session.Run.Stop(null);
        Assert.Contains("folded", Card("llm").Find(".card").ClassName!, StringComparison.Ordinal);
    }

    [Fact]
    public void SetAllCollapsed_SomeCards_IsOneChangeAndRoundTrips()
    {
        var changes = 0;
        _model.Changed += () => changes++;

        _model.SetAllCollapsed(true);
        _model.SetAllCollapsed(true);

        Assert.Equal(1, changes);
        Assert.True(_model.IsDirty);
        Assert.All(_model.ToDocument().Widgets, widget => Assert.True(widget.Collapsed));
        _model.SetAllCollapsed(false);
        Assert.All(_model.ToDocument().Widgets, widget => Assert.False(widget.Collapsed));
    }

    [Fact]
    public void AddNode_BesideCollapsedCards_IsExpanded()
    {
        _model.SetAllCollapsed(true);

        Assert.False(_model.AddNode("flowchemy.llm-chat", 0, 0).Collapsed);
    }

    private static List<string?> Ports(IRenderedComponent<NodeCard> cut) =>
        [.. cut.FindAll("[data-port-in], [data-port-out]").Select(port => port.GetAttribute("data-port-in") ?? port.GetAttribute("data-port-out"))];

    private IRenderedComponent<NodeCard> Card(string id) => Render<NodeCard>(parameters => parameters
        .Add(card => card.Node, _model.Find(id)!)
        .AddCascadingValue(_session));
}
