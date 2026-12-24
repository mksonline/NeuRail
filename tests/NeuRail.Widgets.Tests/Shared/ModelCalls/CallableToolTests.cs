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
    private readonly FakeTools _tools = new();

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
        _tools.Refuses = new WidgetException("The tool Count isn't confirmed.");

        Assert.Same(_tools.Refuses, await Assert.ThrowsAsync<WidgetException>(FindAsync));
    }

    [Fact]
    public async Task CallAsync_Always_RunsThroughTheRunnerForThisRun()
    {
        var result = await (await FindAsync()).CallAsync(new Dictionary<string, string> { ["text"] = "a b" }, Token);

        Assert.Equal(new ModelCallResult("2"), result);
        Assert.Equal(("Count", Run, "a b"), (_tools.Request!.Tool.Name, _tools.Request.Run, _tools.Request.Inputs["text"]));
    }

    [Fact]
    public async Task CallAsync_ToolFails_IsAnErrorForTheModel()
    {
        _tools.Result = new ToolRunResult(false, new Dictionary<string, string>(), "It stopped.", "Fix it.");

        Assert.Equal(new ModelCallResult("It stopped. Fix it.", Failed: true), await (await FindAsync()).CallAsync(new Dictionary<string, string>(), Token));
    }

    [Fact]
    public void Text_NoneOneOrSeveralOutputs_IsEmptyTheValueOrJson()
    {
        Assert.Equal(string.Empty, CallableTool.Text(new Dictionary<string, string>()));
        Assert.Equal("1", CallableTool.Text(new Dictionary<string, string> { ["a"] = "1" }));
        Assert.Equal("""{"a":"1","b":"2"}""", CallableTool.Text(new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }));
    }

    private Task<CallableTool> FindAsync()
    {
        var services = new ServiceCollection().AddSingleton<IToolCatalog>(_tools).AddSingleton<IToolRunner>(_tools).BuildServiceProvider();
        return CallableTool.FindAsync(new ToolRef("count"), new TestWidgetContext(services, NullLogger.Instance, Run), Token);
    }

    private sealed class FakeTools : IToolCatalog, IToolRunner
    {
        public WidgetException? Refuses { get; set; }

        public ToolRunResult Result { get; set; } = new(true, new Dictionary<string, string> { ["words"] = "2" });

        public ToolRunRequest? Request { get; private set; }

        public Task<ToolDescription> DescribeAsync(ToolRef tool, CancellationToken cancellationToken) => Refuses is null
            ? Task.FromResult(new ToolDescription { Name = "Count", Description = "Counts words", Inputs = [new("text")], OnlyReads = true, MayUseNetwork = false })
            : throw Refuses;

        public Task<ToolRunResult> RunAsync(ToolRunRequest request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(Result);
        }
    }
}
