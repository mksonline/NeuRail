using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Inputs;

namespace NeuRail.Widgets.Tests.Inputs;

public sealed class TextInputWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_WithValue_EmitsValue()
    {
        var harness = new WidgetTestHarness<TextInputWidget>(w => w.Value = "Hello");

        await harness.RunAsync(Token);

        Assert.Equal("Hello", harness.Output(w => w.Text));
    }

    [Fact]
    public void Widget_WithValue_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<TextInputWidget>(w => w.Value = "Hi");

    [Fact]
    public async Task Execute_NoValue_FailsAsRequired()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WidgetTestHarness<TextInputWidget>().RunAsync(Token));

        Assert.Equal("\"Text\" is required.", exception.Message);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws()
    {
        var harness = new WidgetTestHarness<TextInputWidget>(w => w.Value = "Hello");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.RunAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Descriptor_Always_DescribesATextSource()
    {
        var descriptor = WidgetDescriptor.Create<TextInputWidget>();

        Assert.Equal(("flowchemy.text-input", "Text Input", "Inputs", "TextFields"), (descriptor.TypeId, descriptor.Name, descriptor.Category, descriptor.Icon));
        Assert.Empty(descriptor.Inputs);
        Assert.Equal(("text", "text"), (descriptor.Outputs[0].Id, descriptor.Outputs[0].DataType));
        var value = Assert.Single(descriptor.Properties);
        Assert.Equal(("value", Editors.MultilineText, true, "e.g. World"), (value.Id, value.Editor, value.Required, value.Placeholder));
    }
}
