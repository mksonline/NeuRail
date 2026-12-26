using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;

namespace NeuRail.Core.Tests.Descriptors;

/// <summary>Which outputs a widget shows as results (R9.4): the rule the engine and the editor share.</summary>
public sealed class ShownResultsTests
{
    [Fact]
    public void Of_ByItself_IsTheMainOutputWhileNothingIsLinkedToIt()
    {
        var widget = Widget(Port("answer"), Port("rounds"));

        Assert.Equal(["answer"], Shown(widget));
        Assert.Empty(Shown(widget, linked: ["answer"]));
        Assert.Equal(["answer"], Shown(widget, linked: ["rounds"]));
        Assert.Empty(Shown(widget, insideFrame: true));
        Assert.Empty(Shown(widget with { VariablesProperty = "rows" }));
        Assert.Empty(Shown(Widget(Port("ontology", "ontology"))));
        Assert.Empty(Shown(Widget()));
    }

    [Theory]
    [InlineData("table", "table-source")]
    [InlineData("documents", "knowledge")]
    public void Of_OnlyThePointerToTheDataLinked_ShowsNothingByItself(string main, string pointer)
    {
        // As for Chat: the widget reads nothing then, so its card doesn't say it shows a result.
        var widget = Widget(Port("rows", main), Port("source", pointer));

        Assert.Equal(["rows"], Shown(widget));
        Assert.Empty(Shown(widget, linked: ["source"]));
        Assert.Equal(["rows"], Shown(widget, new ResultSettings { Show = true }, linked: ["source"]));
    }

    [Fact]
    public void Of_AHub_ShowsItsAnswerAndNeverWhatItLinks()
    {
        // DEC-173: what a Hub names is for the outputs linked to it. Its Answer is its result, until an output takes the Hub.
        var hub = Widget(Port("hub", "hub"), Port("answer", "answer"));

        Assert.Equal(["answer"], ShownResults.MainOutputs(hub).Select(port => port.Id));
        Assert.Equal(["answer"], Shown(hub));
        Assert.Empty(Shown(hub, linked: ["hub"]));
        Assert.Empty(Shown(hub, linked: ["answer"]));
        Assert.Equal(["answer"], Shown(hub, new ResultSettings { Outputs = new Dictionary<string, string> { ["answer"] = "Greeting" } }, linked: ["hub"]));
        Assert.Empty(ShownResults.MainOutputs(Widget(Port("hub", "hub"))));
    }

    [Fact]
    public void Of_FrameOwner_NeverShowsTheOutputThatFeedsItsFrame() =>
        Assert.Equal(["results"], Shown(Widget(Port("item"), Port("results")) with { Frame = new FrameDescriptor("item", "result") }));

    [Fact]
    public void Of_Branches_ShowsEachThatIsNotLinked()
    {
        var widget = Widget(Port("yes") with { Branch = true }, Port("no") with { Branch = true });

        Assert.Equal(["yes", "no"], Shown(widget));
        Assert.Equal(["no"], Shown(widget, linked: ["yes"]));
    }

    [Fact]
    public void Of_AChoice_WinsOverTheDefault()
    {
        var widget = Widget(Port("answer"), Port("rounds"));

        Assert.Empty(Shown(widget, new ResultSettings { Show = false, Outputs = new Dictionary<string, string> { ["answer"] = "A" } }));
        Assert.Equal(["answer"], Shown(widget, new ResultSettings { Show = true }, linked: ["answer"], insideFrame: true));
        Assert.Equal(["rounds"], Shown(widget, new ResultSettings { Outputs = new Dictionary<string, string> { ["rounds"] = "R", ["unknown"] = "U" } }));
    }

    [Fact]
    public void Of_Names_AreTrimmed_AndAnOutputWithoutOneTakesTheWidgets()
    {
        var widget = Widget(Port("a"), Port("b"));
        var settings = new ResultSettings { Name = " All ", Outputs = new Dictionary<string, string> { ["a"] = " Mine ", ["b"] = " " } };

        Assert.Equal([("Mine", true), ("All", true)], ShownResults.Of(widget, null, settings, _ => false, false).Select(shown => (shown.Name, shown.Asked)));
        Assert.Equal([("All", false)], ShownResults.Of(widget, null, new ResultSettings { Name = " All " }, _ => false, false).Select(shown => (shown.Name, shown.Asked)));
    }

    private static IEnumerable<string> Shown(WidgetDescriptor widget, ResultSettings? settings = null, string[]? linked = null, bool insideFrame = false) =>
        ShownResults.Of(widget, null, settings, port => linked?.Contains(port) == true, insideFrame).Select(shown => shown.Port.Id);

    private static PortDescriptor Port(string id, string dataType = "text") => new(id, id, dataType, false, false, null);

    private static WidgetDescriptor Widget(params PortDescriptor[] outputs) =>
        new() { TypeId = "test.widget", Name = "Widget", Category = "Test", Version = 1, Inputs = [], Outputs = outputs, Properties = [] };
}
