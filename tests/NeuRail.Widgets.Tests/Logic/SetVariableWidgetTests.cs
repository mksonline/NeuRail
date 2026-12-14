using NeuRail.Core.Descriptors;
using NeuRail.Core.Validation;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Logic;

namespace NeuRail.Widgets.Tests.Logic;

/// <summary>Set Variable (R1.45): sets a runtime variable from an expression the engine has already evaluated.</summary>
public sealed class SetVariableWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_NothingLinked_SetsTheVariableAndPassesTheValueOn()
    {
        var harness = new WidgetTestHarness<SetVariableWidget>(w =>
        {
            w.Name = " Answer ";
            w.Value = "42";
        });

        await harness.RunAsync(Token);

        Assert.Equal("42", harness.Context.Variables["Answer"]);
        Assert.Equal("42", harness.Output(w => w.Output));
    }

    [Fact]
    public async Task Execute_InputLinked_PassesTheInputOn()
    {
        var harness = new WidgetTestHarness<SetVariableWidget>(w =>
        {
            w.Name = "Answer";
            w.Value = "42";
        }).WithInput(w => w.Input, "the text");

        await harness.RunAsync(Token);

        Assert.Equal("42", harness.Context.Variables["Answer"]);
        Assert.Equal("the text", harness.Output(w => w.Output));
    }

    [Theory]
    [InlineData("$var:Answer")]
    [InlineData("2nd")]
    [InlineData("has space")]
    public void Validate_InvalidName_PointsAtTheName(string name)
    {
        var issue = Assert.Single(new SetVariableWidget { Name = name, Value = "1" }.Validate());

        Assert.Equal((IssueCodes.InvalidPropertyValue, "name"), (issue.Code, issue.Path));
    }

    [Fact]
    public async Task Execute_NoName_FailsAsRequired()
    {
        var harness = new WidgetTestHarness<SetVariableWidget>(w => w.Value = "1");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Contains("Variable", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Descriptor_Always_HasAnExpressionValueInTheLogicCategory()
    {
        var descriptor = WidgetDescriptor.Create<SetVariableWidget>();

        Assert.Equal(("flowchemy.set-variable", "Logic"), (descriptor.TypeId, descriptor.Category));
        Assert.False(descriptor.Inputs.Single().Required);
        Assert.Equal(["name", "value"], descriptor.Properties.Select(property => property.Id));
        Assert.Equal(Editors.Expression, descriptor.Properties[1].Editor);
    }

    [Fact]
    public void Widget_WithNameAndValue_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<SetVariableWidget>(w =>
        {
            w.Name = "Answer";
            w.Value = "round($var:Total * 1.2, 2)";
        });
}
