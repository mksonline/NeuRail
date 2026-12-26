using Bunit;
using NeuRail.Web.Client.Editor;
using NeuRail.Web.Client.Tests.TestDoubles;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary>Pinned sample data on an answer (DEC-091, DEC-173): a Hub's Answer is pinned as text, its Hub output takes no pin.</summary>
public sealed class PinPanelTests : ClientTestContext
{
    [Fact]
    public void Save_OnAHubsAnswer_PinsItAsTextAndOffersNoPinForWhatItLinks()
    {
        var model = new EditorModel([.. TestWidgets.All, TestWidgets.Hub]);
        var session = new EditorSession(model, Guid.NewGuid());
        var hub = model.AddNode("flowchemy.hub", 0, 0);
        var cut = Render<PinPanel>(parameters => parameters.Add(panel => panel.Node, hub).AddCascadingValue(session));

        Assert.Equal(["answer"], cut.FindAll(".pin-row").Select(row => row.GetAttribute("data-port")));
        cut.On("[data-port=answer] .pin-edit", each => each.Click());
        cut.On(".pin-draft textarea", each => each.Change("A sample answer"));
        cut.On(".pin-save", each => each.Click());

        cut.WaitForAssertion(() => Assert.Single(Api.Pins));
        Assert.Equal((hub.Id, "answer", "text"), (Api.Pins[0].Pin.WidgetId, Api.Pins[0].Pin.PortId, Api.Pins[0].Pin.DataType));
    }
}
