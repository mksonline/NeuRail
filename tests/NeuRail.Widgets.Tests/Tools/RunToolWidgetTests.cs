using NeuRail.Core.Descriptors;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Tools;

/// <summary>Run Tool passes its named inputs to the tool runner and one output on (Q14, DEC-033).</summary>
public sealed class RunToolWidgetTests
{
    [Fact]
    public void Widget_Configured_RoundTripsThroughJson() =>
        WidgetAssert.RoundTrips<RunToolWidget>(w =>
        {
            w.Tool = new ToolRef("word-count");
            w.Output = "words";
        });

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Descriptor_Always_DescribesAToolStep()
    {
        var descriptor = WidgetDescriptor.Create(typeof(RunToolWidget));

        Assert.Equal(("flowchemy.run-tool", "Tools"), (descriptor.TypeId, descriptor.Category));
        var input = Assert.Single(descriptor.Inputs);
        Assert.True(input.Multiple);
        Assert.False(input.Required);
        Assert.Equal([("tool", Editors.Tool, true), ("output", Editors.Text, false)], descriptor.Properties.Select(p => (p.Id, p.Editor, p.Required)));
    }

    [Fact]
    public async Task Execute_NamedInputs_GoToTheRunnerByName()
    {
        var runner = new FakeToolRunner(new ToolRunResult(true, new Dictionary<string, string> { ["words"] = "3" }));
        var harness = Harness(runner).WithInput(w => w.Inputs, "text", "one two three").WithInput(w => w.Inputs, "tone", "warm");

        await harness.RunAsync(Token);

        Assert.Equal(new ToolRef("Count"), runner.Request!.Tool);
        Assert.Equal(new Dictionary<string, string> { ["text"] = "one two three", ["tone"] = "warm" }, runner.Request.Inputs);
        Assert.Equal("3", harness.Output(w => w.Result));
    }

    [Fact]
    public async Task Execute_UnnamedLinks_GoAsOneUnnamedInput()
    {
        var runner = new FakeToolRunner(new ToolRunResult(true, new Dictionary<string, string>()));
        var harness = Harness(runner).WithInput(w => w.Inputs, "a");

        await harness.RunAsync(Token);

        Assert.Equal("a", runner.Request!.Inputs[string.Empty]);
        Assert.Equal(string.Empty, harness.Output(w => w.Result));
    }

    [Fact]
    public async Task Execute_SeveralOutputs_PassesThemAsJsonOrTheChosenOne()
    {
        var outputs = new Dictionary<string, string> { ["words"] = "3", ["lines"] = "1" };
        var all = Harness(new FakeToolRunner(new ToolRunResult(true, outputs)));
        var one = Harness(new FakeToolRunner(new ToolRunResult(true, outputs)), output: "LINES");

        await all.RunAsync(Token);
        await one.RunAsync(Token);

        Assert.Equal("{\"words\":\"3\",\"lines\":\"1\"}", all.Output(w => w.Result));
        Assert.Equal("1", one.Output(w => w.Result));
    }

    [Fact]
    public async Task Execute_UnknownOutput_SaysWhichExist()
    {
        var harness = Harness(new FakeToolRunner(new ToolRunResult(true, new Dictionary<string, string> { ["words"] = "3" })), output: "lines");

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal("The tool Count has no output named \"lines\".", exception.Message);
        Assert.Equal("Use one of: words.", exception.Recommendation);
    }

    [Fact]
    public async Task Execute_RunnerRefuses_FailsWithItsMessage()
    {
        var harness = Harness(new FakeToolRunner(new ToolRunResult(false, new Dictionary<string, string>(), "Tools are turned off.", "Turn them on.")));

        var exception = await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));

        Assert.Equal(("Tools are turned off.", "Turn them on."), (exception.Message, exception.Recommendation));
    }

    [Fact]
    public async Task Execute_NoTool_FailsAsRequired()
    {
        var harness = new WidgetTestHarness<RunToolWidget>(configureServices: services => services.AddSingleton<IToolRunner>(new FakeToolRunner(new ToolRunResult(true, new Dictionary<string, string>()))));

        await Assert.ThrowsAsync<WidgetException>(() => harness.RunAsync(Token));
    }

    private static WidgetTestHarness<RunToolWidget> Harness(FakeToolRunner runner, string output = "") =>
        new(w =>
        {
            w.Tool = new ToolRef("Count");
            w.Output = output;
        }, services => services.AddSingleton<IToolRunner>(runner));

    private sealed class FakeToolRunner(ToolRunResult result) : IToolRunner
    {
        public ToolRunRequest? Request { get; private set; }

        public Task<ToolRunResult> RunAsync(ToolRunRequest request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(result);
        }
    }
}
