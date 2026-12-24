using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Widgets.Tools;
using Microsoft.Extensions.DependencyInjection;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests.Integration;

/// <summary>
/// A step that acts on something outside the run is never taken from the step cache (Iteration 7, Q12, DEC-136): a write
/// skipped the second time would be a write that never happened.
/// </summary>
public sealed class OutsideActionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Post")]
    [InlineData("Put")]
    [InlineData("Patch")]
    [InlineData("Delete")]
    public async Task RunAsync_HttpRequestThatWrites_IsSentOnEveryRun(string method)
    {
        var http = new CountingHttp();

        var second = await RunTwiceAsync(http, "flowchemy.http-request", new JsonObject { ["url"] = "https://api.example.com/orders", ["method"] = method });

        Assert.Equal(2, http.Calls);
        Assert.False(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_HttpRequestThatReads_IsReusedOnTheSecondRun()
    {
        var http = new CountingHttp();

        var second = await RunTwiceAsync(http, "flowchemy.http-request", new JsonObject { ["url"] = "https://api.example.com/orders" });

        Assert.Equal(1, http.Calls);
        Assert.True(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
    }

    [Fact]
    public async Task RunAsync_RunTool_RunsOnEveryRun()
    {
        var tools = new CountingTools();

        var second = await RunTwiceAsync(tools, "flowchemy.run-tool", new JsonObject { ["tool"] = "add-note" });

        Assert.Equal(2, tools.Calls);
        Assert.False(Assert.Single(second.OfType<WidgetSucceeded>()).FromCache);
    }

    private static async Task<List<RunEvent>> RunTwiceAsync<T>(T service, string type, JsonObject properties)
        where T : class
    {
        var services = new ServiceCollection().AddSingleton(TimeProvider.System);
        foreach (var contract in typeof(T).GetInterfaces())
        {
            services.AddSingleton(contract, service).AddWidgetService(contract);
        }

        var harness = new EngineHarness(
            catalog: new WidgetCatalog([typeof(HttpRequestWidget), typeof(RunToolWidget)]), services: services.BuildServiceProvider());
        var workflow = Workflow([Node("step", type, properties)]);
        await harness.RunAsync(workflow, Token);
        return await harness.RunAsync(workflow, Token);
    }

    private sealed class CountingHttp : IWidgetHttp
    {
        public int Calls { get; private set; }

        public Task<WidgetHttpResponse> SendAsync(WidgetHttpRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new WidgetHttpResponse(200, "done", "text/plain"));
        }
    }

    private sealed class CountingTools : IToolRunner
    {
        public int Calls { get; private set; }

        public Task<ToolRunResult> RunAsync(ToolRunRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new ToolRunResult(true, new Dictionary<string, string>()));
        }
    }
}
