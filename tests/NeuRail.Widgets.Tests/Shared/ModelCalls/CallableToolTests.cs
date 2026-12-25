using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Shared.ModelCalls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace NeuRail.Widgets.Tests.Shared.ModelCalls;

/// <summary>A tool of the Tools page as something a model may call: described by the catalog, run by the runner.</summary>
public sealed class CallableToolTests
{
    private static readonly RunInfo Run = new("run-1", "workspace", "agent");
    private static readonly ToolDescription Count = new() { Name = "Count", Description = "Counts words", Inputs = [new("text")], OnlyReads = true, MayUseNetwork = false };
    private readonly FakeToolbox _tools = new FakeToolbox { OnRun = _ => FakeToolbox.Gives("2") }.Add(Count);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FindAsync_Tool_TakesWhatTheCatalogSays()
    {
        var tool = await FindAsync();

        Assert.Equal(("Count", "Counts words", true, false, "text"), (tool.Name, tool.Description, tool.OnlyReads, tool.MayUseNetwork, Assert.Single(tool.Inputs).Name));
    }

    [Fact]
    public void ToolDescription_ThatSaysNothing_ChangesSomethingAndUsesTheNetwork()
    {
        var tool = new ToolDescription { Name = "Count" };

        Assert.Equal((false, true), (tool.OnlyReads, tool.MayUseNetwork));
    }

    [Fact]
    public async Task FindAsync_ToolThatMayNotRun_SaysWhy()
    {
        var refused = await Assert.ThrowsAsync<WidgetException>(() => FindAsync("other"));

        Assert.Contains("doesn't exist", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallAsync_Always_RunsThroughTheRunnerForThisRun()
    {
        var result = await (await FindAsync()).CallAsync(new Dictionary<string, string> { ["text"] = "a b" }, Token);

        Assert.Equal(new ModelCallResult("2"), result);
        var ran = Assert.Single(_tools.Ran);
        Assert.Equal(("Count", Run, "a b"), (ran.Tool.Name, ran.Run, ran.Inputs["text"]));
    }

    [Fact]
    public async Task CallAsync_ToolFails_IsAnErrorForTheModel()
    {
        _tools.OnRun = _ => new ToolRunResult(false, new Dictionary<string, string>(), "It stopped.", "Fix it.");

        Assert.Equal(new ModelCallResult("It stopped. Fix it.", Failed: true), await (await FindAsync()).CallAsync(new Dictionary<string, string>(), Token));
    }

    public static TheoryData<ToolDescription> Edits => new()
    {
        Count with { Description = "Deletes words" },
        Count with { OnlyReads = false },
        Count with { MayUseNetwork = true },
        Count with { Inputs = [new("path")] },
        Count with { Inputs = [new("text", "Where to send it")] },
        Count with { Inputs = [new("text"), new("path")] },
    };

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task CallAsync_ToolSaysSomethingElseThanWhenItWasShown_DoesntRun(ToolDescription edited)
    {
        var tool = await FindAsync();
        _tools.Add(edited);

        var result = await tool.CallAsync(new Dictionary<string, string> { ["text"] = "a b" }, Token);

        Assert.True(result.Failed);
        Assert.Contains("was changed while the step ran", result.Text, StringComparison.Ordinal);
        Assert.Empty(_tools.Ran);
    }

    [Fact]
    public void Text_NoneOneOrSeveralOutputs_IsEmptyTheValueOrJson()
    {
        Assert.Equal(string.Empty, CallableTool.Text(new Dictionary<string, string>()));
        Assert.Equal("1", CallableTool.Text(new Dictionary<string, string> { ["a"] = "1" }));
        Assert.Equal("""{"a":"1","b":"2"}""", CallableTool.Text(new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }));
    }

    private Task<CallableTool> FindAsync(string name = "Count")
    {
        var services = new ServiceCollection().AddSingleton<IToolCatalog>(_tools).AddSingleton<IToolRunner>(_tools).BuildServiceProvider();
        return CallableTool.FindAsync(new ToolRef(name), new TestWidgetContext(services, NullLogger.Instance, Run), Token);
    }
}
