using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Outputs;

namespace NeuRail.Widgets.Tests.Outputs;

public sealed class TextOutputWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_Text_PublishesItWithTheTitle()
    {
        var harness = new WidgetTestHarness<TextOutputWidget>(w => w.Title = "Greeting").WithInput(w => w.Text, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal(new PublishedResult("Hello", "Greeting"), Assert.Single(harness.Published));
    }

    [Fact]
    public async Task Execute_NoTitle_PublishesWithoutOne()
    {
        var harness = new WidgetTestHarness<TextOutputWidget>().WithInput(w => w.Text, "Hello");

        await harness.RunAsync(Token);

        Assert.Equal(new PublishedResult("Hello", null), Assert.Single(harness.Published));
    }

    [Fact]
    public async Task Execute_NoTextLinked_FailsAsAMissingInput()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WidgetTestHarness<TextOutputWidget>().RunAsync(Token));

        Assert.Equal("The input \"Text\" has no value.", exception.Message);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        var harness = new WidgetTestHarness<TextOutputWidget>().WithInput(w => w.Text, "Hello");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Widget_WithTitle_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<TextOutputWidget>(w => w.Title = "Greeting");

    [Fact]
    public void Descriptor_Always_DescribesATextSinkWithAnOptionalTitle()
    {
        var descriptor = WidgetDescriptor.Create<TextOutputWidget>();

        Assert.Equal(("flowchemy.text-output", "Text Output", "Outputs", "Output"), (descriptor.TypeId, descriptor.Name, descriptor.Category, descriptor.Icon));
        Assert.Equal(("text", "text", true), (descriptor.Inputs[0].Id, descriptor.Inputs[0].DataType, descriptor.Inputs[0].Required));
        Assert.Empty(descriptor.Outputs);
        var title = Assert.Single(descriptor.Properties);
        Assert.Equal(("title", false, "e.g. Greeting"), (title.Id, title.Required, title.Placeholder));
    }
}
