using Bunit;
using NeuRail.Core.Model;
using NeuRail.Web.Client.Api;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Show as result on a card (R9.4): the switch tells what a run will do, and the file holds only a real choice.</summary>
public sealed class ShowResultEditorTests : ClientTestContext
{
    private readonly EditorModel _model = new(TestWidgets.All);

    private EditorNode Llm => _model.Find("llm-chat")!;

    [Fact]
    public void ShowsResult_ByItself_FollowsTheLink()
    {
        _model.AddNode("flowchemy.llm-chat", 0, 0);
        Assert.True(_model.ShowsResult(Llm));

        _model.AddLinked("flowchemy.prompt-template", 400, 0, new PortAddress("llm-chat", "response"));

        Assert.False(_model.ShowsResult(Llm));
        Assert.True(_model.ShowsResult(_model.Find("prompt-template")!));
    }

    [Fact]
    public void SetShowsResult_BackToWhatItDoesByItself_LeavesNothingInTheFile()
    {
        _model.AddNode("flowchemy.llm-chat", 0, 0);

        _model.SetShowsResult("llm-chat", false);
        var off = _model.ToDocument().Widgets[0].Result;
        _model.SetShowsResult("llm-chat", true);

        Assert.False(off!.Show);
        Assert.Null(_model.ToDocument().Widgets[0].Result);
    }

    [Fact]
    public void SetResultName_TrimsAndRoundTrips_AndABlankOneGoes()
    {
        _model.AddNode("flowchemy.llm-chat", 0, 0);

        _model.SetResultName("llm-chat", null, "  Greeting ");

        var document = _model.ToDocument();
        Assert.Equal("Greeting", document.Widgets[0].Result!.Name);
        var again = new EditorModel(TestWidgets.All);
        again.Load(document);
        Assert.Equal(document.Widgets[0].Result, again.ToDocument().Widgets[0].Result);
        _model.SetResultName("llm-chat", null, " ");
        Assert.Null(_model.ToDocument().Widgets[0].Result);
    }

    [Fact]
    public void Card_NamedOutputs_HasANameForEach_AndTheSwitchTurnsThemOff()
    {
        _model.Load(new WorkflowDocument
        {
            Id = "main",
            Name = "Main",
            Widgets = [new WidgetNode { Id = "llm-chat", Type = "flowchemy.llm-chat", Version = 1, Position = default, Result = new ResultSettings { Outputs = new Dictionary<string, string> { ["response"] = "Approved" } } }],
        });
        var cut = Card();

        var name = Assert.Single(cut.FindAll(".result-name"));
        Assert.Equal(("Approved", "Name of the result of LLM Chat, Name of Response"), (name.GetAttribute("value"), name.GetAttribute("aria-label")));
        name.Change("Needs review");
        Assert.Equal("Needs review", Llm.Result!.Outputs!["response"]);

        cut.Find("#llm-chat-shows-result").Change(false);

        Assert.Equal((false, null), (Llm.Result!.Show, Llm.Result.Outputs));
        Assert.Empty(cut.FindAll(".result-name"));
    }

    [Fact]
    public void Card_PreviewFromTheLastCheck_OpensOnAClick()
    {
        _model.AddNode("flowchemy.prompt-template", 0, 0);
        var session = new EditorSession(_model, Guid.NewGuid());
        session.SetCheck(new CheckResultDto([], null!, []) { Previews = new Dictionary<string, string> { ["prompt-template"] = "Explain {input}.\n\nTone: kind" } });
        var cut = Render<NodeCard>(parameters => parameters.AddCascadingValue(session).Add(card => card.Node, _model.Find("prompt-template")!));

        Assert.Empty(cut.FindAll(".preview"));
        cut.FindAll("button").Single(button => button.TextContent.Contains("Preview the text", StringComparison.Ordinal)).Click();

        Assert.Equal("Explain {input}.\n\nTone: kind", cut.Find(".preview").TextContent);
    }

    private IRenderedComponent<CardResult> Card() =>
        Render<CardResult>(parameters => parameters.AddCascadingValue(new EditorSession(_model, Guid.NewGuid())).Add(card => card.Node, Llm));
}
