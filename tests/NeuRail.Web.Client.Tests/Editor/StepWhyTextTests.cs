using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Widgets;
using NeuRail.Web.Client.Editor;

namespace NeuRail.Web.Client.Tests.Editor;

/// <summary><i>Why did this run?</i> (DEC-091) in words, with the widget's own names.</summary>
public sealed class StepWhyTextTests
{
    private static readonly WidgetDescriptor Llm = new()
    {
        TypeId = "llm.chat",
        Version = 1,
        Name = "LLM Chat",
        Category = "Models",
        Inputs = [new PortDescriptor("prompt", "Prompt", "text", true, false, null)],
        Outputs = [],
        Properties = [new PropertyDescriptor { Id = "temperature", Label = "Temperature", Editor = "number", ValueType = "number", Required = false, Group = PropertyGroup.Basic }],
    };

    public static TheoryData<StepWhyKind, string> Kinds => new()
    {
        { StepWhyKind.CacheHit, "Reused its last result: nothing it depends on changed." },
        { StepWhyKind.NoEarlierRun, "Ran: no earlier result of it is kept (its first run, or the cache was cleared or expired)." },
        { StepWhyKind.CacheOff, "Ran: the run was started with reuse off, so nothing was reused and what this step keeps was rebuilt." },
        { StepWhyKind.RunThisStep, "Ran: Run this step always runs its widget and rebuilds what it keeps." },
        { StepWhyKind.Breakpoint, "Ran: it has a breakpoint, so it runs to reach its checkpoints." },
        { StepWhyKind.Pinned, "Didn't run: its outputs are pinned sample data." },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Describe_EachKind_SaysWhyInWords(StepWhyKind kind, string expected)
    {
        Assert.Equal(expected, StepWhyText.Describe(new StepWhy(kind), fromCache: false, Llm));
    }

    [Fact]
    public void Describe_ChangedParts_NamesThemAsTheWidgetDoes()
    {
        var why = new StepWhy(StepWhyKind.Changed) { Changed = ["property:temperature", "input:prompt", "settings"] };

        Assert.Equal(
            "Ran because Temperature, the input Prompt and a saved assistant, credential or query value it uses changed.",
            StepWhyText.Describe(why, fromCache: false, Llm));
    }

    [Fact]
    public void Describe_StoreRelabelled_SaysSo()
    {
        var why = new StepWhy(StepWhyKind.Changed) { Changed = ["store-label"] };

        Assert.Equal("Ran because the label of a store it reads changed.", StepWhyText.Describe(why, fromCache: false, Llm));
    }

    [Fact]
    public void Describe_UnknownWidget_FallsBackToTheIds()
    {
        var why = new StepWhy(StepWhyKind.Changed) { Changed = ["property:temperature", "input:prompt/1"] };

        Assert.Equal("Ran because temperature and the input prompt changed.", StepWhyText.Describe(why, fromCache: false, descriptor: null));
    }

    [Fact]
    public void Describe_RunStoredBeforeWhy_SaysOnlyWhetherItRan()
    {
        Assert.Equal(("Ran.", "Reused its last result."), (StepWhyText.Describe(null, false, Llm), StepWhyText.Describe(null, true, Llm)));
    }

    [Fact]
    public void Tokens_Usage_ShowsTheTotalAndItsParts()
    {
        Assert.Equal("1,412 tokens (1,380 in, 32 out)", StepWhyText.Tokens(new ModelUsage(1380, 32)));
        Assert.Null(StepWhyText.Tokens(new ModelUsage(null, null)));
        Assert.Null(StepWhyText.Tokens(null));
    }
}
