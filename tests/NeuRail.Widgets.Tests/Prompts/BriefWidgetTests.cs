using NeuRail.Core.Descriptors;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Prompts;

namespace NeuRail.Widgets.Tests.Prompts;

/// <summary>Brief (R1.52, R9.6): its placeholders, its optional details, its preview, and the versions of its text.</summary>
public sealed class BriefWidgetTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Execute_LinkedInput_FillsTheInputPlaceholder()
    {
        var harness = Brief("Write a cheerful one-line hello to {input}.").WithInput(w => w.Input, "World");

        await harness.RunAsync(Token);

        Assert.Equal("Write a cheerful one-line hello to World.", harness.Output(w => w.Prompt));
    }

    [Fact]
    public async Task Execute_SeveralLinkedInputs_JoinsThemWithABlankLine()
    {
        var harness = Brief("Notes:\n{input}").WithInput(w => w.Input, "One").WithInput(w => w.Input, "Two");

        await harness.RunAsync(Token);

        Assert.Equal("Notes:\nOne\n\nTwo", harness.Output(w => w.Prompt));
    }

    [Fact]
    public async Task Execute_NamedInputs_FillTheirPlaceholders()
    {
        var harness = Brief("{who} writes about {topic}.").WithInput(w => w.Input, "who", "Ada").WithInput(w => w.Input, "topic", "engines");

        await harness.RunAsync(Token);

        Assert.Equal("Ada writes about engines.", harness.Output(w => w.Prompt));
    }

    [Fact]
    public async Task Execute_DoubledBraces_GiveLiteralBracesAndOtherBracesStayAsTheyAre()
    {
        var harness = Brief("{{input}} is {input}; JSON: {\"a\": 1} and {{\"b\": 2}}").WithInput(w => w.Input, "World");

        await harness.RunAsync(Token);

        Assert.Equal("{input} is World; JSON: {\"a\": 1} and {\"b\": 2}", harness.Output(w => w.Prompt));
    }

    [Fact]
    public async Task Execute_PlaceholderWithoutValue_StaysAsItIs()
    {
        var harness = Brief("Hello {name}!");

        await harness.RunAsync(Token);

        Assert.Equal("Hello {name}!", harness.Output(w => w.Prompt));
    }

    [Fact]
    public async Task Execute_InputPlaceholderWithNothingLinked_SaysToLinkOrRemoveIt()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => Brief("Explain {input}.").RunAsync(Token));

        Assert.Equal("The brief uses {input}, but nothing is linked to Input.", exception.Message);
        Assert.Equal("Link a widget to Input, or remove {input} from the brief.", exception.Recommendation);
    }

    [Fact]
    public async Task Execute_NoBrief_FailsAsRequired()
    {
        var exception = await Assert.ThrowsAsync<WidgetException>(() => new WidgetTestHarness<BriefWidget>().RunAsync(Token));

        Assert.Equal("\"Brief\" is required.", exception.Message);
    }

    [Fact]
    public async Task Execute_Cancelled_Throws() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Brief("Hi").RunAsync(new CancellationToken(canceled: true)));

    [Fact]
    public async Task Execute_Details_AddOneLineEachUnderTheText()
    {
        var harness = new WidgetTestHarness<BriefWidget>(w =>
        {
            w.Brief = "Explain expenses.";
            w.Audience = " new hires ";
            w.Tone = "  ";
            w.Length = "under 200 words";
            w.Format = "three bullets";
        });

        await harness.RunAsync(Token);

        Assert.Equal("Explain expenses.\n\nAudience: new hires\nLength: under 200 words\nFormat: three bullets", harness.Output(w => w.Prompt));
    }

    [Fact]
    public void Preview_IsTheWholeTextWithPlaceholdersLeft() =>
        Assert.Equal(
            "Explain {input} to {who} in {braces}.\n\nTone: $var:Tone",
            new BriefWidget { Brief = "Explain {input} to {who} in {{braces}}.", Tone = "$var:Tone" }.Preview());

    [Fact]
    public void Placeholders_NameWhatNamedInputsMustFill_OncePerName()
    {
        IPlaceholderWidget widget = new BriefWidget { Brief = "{who} met {topic}, {who} and {input}; {{escaped}} { spaced } {\"json\": true}" };

        Assert.Equal(["who", "topic"], widget.Placeholders);
        Assert.Equal("brief", widget.PlaceholderProperty);
    }

    [Fact]
    public void Descriptor_Always_PutsTheBriefFirstAndKeepsVersionsAdvanced()
    {
        var descriptor = WidgetDescriptor.Create<BriefWidget>();

        Assert.Equal(("flowchemy.brief", "Brief", 2), (descriptor.TypeId, descriptor.Name, descriptor.Version));
        var input = Assert.Single(descriptor.Inputs);
        Assert.Equal(("input", "text", false, true), (input.Id, input.DataType, input.Required, input.Multiple));
        Assert.Equal(("prompt", "text"), (descriptor.Outputs[0].Id, descriptor.Outputs[0].DataType));
        Assert.Equal(
            [
                ("brief", Editors.MultilineText, true, PropertyGroup.Basic), ("audience", Editors.Text, false, PropertyGroup.Basic), ("tone", Editors.Text, false, PropertyGroup.Basic),
                ("length", Editors.Text, false, PropertyGroup.Basic), ("format", Editors.Text, false, PropertyGroup.Basic), ("versions", Editors.Versions, false, PropertyGroup.Advanced),
            ],
            descriptor.Properties.Select(property => (property.Id, property.Editor, property.Required, property.Group)));
    }

    [Fact]
    public void Widget_WithEverySetting_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<BriefWidget>(w =>
        {
            w.Brief = "Explain {input}.";
            w.Audience = "new hires";
            w.Tone = "friendly";
            w.Length = "short";
            w.Format = "bullets";
            w.Versions = new() { ["1"] = "Explain it.", ["2"] = "Explain {input}." };
        });

    private static WidgetTestHarness<BriefWidget> Brief(string text) => new(w => w.Brief = text);
}
