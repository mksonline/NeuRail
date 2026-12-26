using NeuRail.Core.Descriptors;
using NeuRail.Core.Runs;
using NeuRail.Core.Services;
using NeuRail.Core.Widgets;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Models;

/// <summary>The Lead Agent by itself (R7.10): what its model is offered, and its settings. With real helpers it is tested in the engine's tests.</summary>
public sealed class LeadAgentWidgetTests
{
    private readonly ScriptedChatClient _model = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private WidgetTestHarness<LeadAgentWidget> Lead(Helpers? helpers, Action<LeadAgentWidget>? configure = null)
    {
        var harness = new WidgetTestHarness<LeadAgentWidget>(
            w =>
            {
                w.Agent = new AgentRef("Agent");
                configure?.Invoke(w);
            },
            services => services.AddSingleton<IChatClientProvider>(_model)).WithAgent(TestAgents.On("Scripted", "scripted")).WithInput(w => w.Task, "Where is order 7?");
        harness.Context.Helpers = helpers;
        return harness;
    }

    private static Dictionary<string, object?> Task(string task) => new() { ["task"] = task };

    [Fact]
    public async Task Execute_Helpers_AreOfferedByNamePurposeAndTaskOnly()
    {
        var helpers = new Helpers(
            new FrameHelper("a", "Order clerk", " Finds an order by its number ") { HasTools = true },
            new FrameHelper("b", "order-clerk!", null),
            new FrameHelper("c", "Prüfer", "Checks"),
            new FrameHelper("d", "你好", "Greets"),
            new FrameHelper("e", new string('x', 100), "Long"));
        _model.Says("Done.");

        await Lead(helpers).RunAsync(Token);

        var offered = _model.Requests[0].Options!.Tools!.OfType<AIFunctionDeclaration>().ToList();
        Assert.Equal(["order_clerk", "order_clerk_2", "prufer", "helper_4", new string('x', 48)], offered.Select(tool => tool.Name));
        Assert.Equal(["Finds an order by its number", "A helper called order-clerk!."], offered.Take(2).Select(tool => tool.Description));
        Assert.All(offered, tool => Assert.Equal(["task"], tool.JsonSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name)));
    }

    [Fact]
    public async Task Execute_HelperAnswers_GoesOnWithItAndCountsTheTaskAsAStep()
    {
        var helpers = new Helpers(new FrameHelper("a", "Order clerk", "Finds orders")) { OnAsk = (_, task) => new FrameItemResult(0, task, RunStatus.Succeeded, "It is late.") };
        _model.Calls(("order_clerk", Task("Order 7?"))).Says("Order 7 is late.");
        var harness = Lead(helpers);

        await harness.RunAsync(Token);

        Assert.Equal("Order 7 is late.", harness.Output(w => w.Answer));
        Assert.Equal(("a", "Order 7?"), Assert.Single(helpers.Asked));
        Assert.StartsWith("Used 1 step and about ", Assert.Single(harness.Traces).Message, StringComparison.Ordinal);
        Assert.Empty(harness.Context.Asked);
    }

    [Theory]
    [InlineData("It broke. Mend it.", null, "Error: order_clerk gave no answer: It broke. Mend it.")]
    [InlineData(null, " ", "Error: order_clerk gave no answer.")]
    [InlineData(null, null, "Error: order_clerk gave no answer.")]
    public async Task Execute_HelperWithoutAnAnswer_TellsTheModel(string? problem, string? value, string expected)
    {
        var helpers = new Helpers(new FrameHelper("a", "Order clerk", "Finds orders"))
        {
            OnAsk = (_, task) => new FrameItemResult(0, task, problem is null ? RunStatus.Succeeded : RunStatus.Failed, value) { Problem = problem },
        };
        _model.Calls(("order_clerk", Task("Order 7?"))).Says("I couldn't find out.");

        await Lead(helpers).RunAsync(Token);

        Assert.Equal(expected, Result(1));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Execute_LastStep_IsNotGivenToAHelperThatNeedsStepsOfItsOwn(bool hasTools, bool asked)
    {
        var helpers = new Helpers(new FrameHelper("a", "Order clerk", "Finds orders") { HasTools = hasTools });
        _model.Calls(("order_clerk", Task("Order 7?"))).Says("From what I have.");

        await Lead(helpers, w => w.MaxSteps = 1).RunAsync(Token);

        Assert.Equal(asked, helpers.Asked.Count == 1);
        Assert.Equal(!asked, Result(1).StartsWith("Error: No step is left for order_clerk", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_EmptyTask_IsSentBack()
    {
        var helpers = new Helpers(new FrameHelper("a", "Order clerk", "Finds orders"));
        _model.Calls(("order_clerk", Task(" "))).Says("Never mind.");

        await Lead(helpers).RunAsync(Token);

        Assert.Empty(helpers.Asked);
        Assert.StartsWith("Error: order_clerk got no task.", Result(1), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Execute_NoHelper_SaysWhatToDo(bool noFrame)
    {
        var failure = await Assert.ThrowsAsync<WidgetException>(() => Lead(noFrame ? null : new Helpers()).RunAsync(Token));

        Assert.Equal(("The lead has no helper.", "Drop a Hub into its frame, and link an Agent card to it."), (failure.Message, failure.Recommendation));
        Assert.Empty(_model.Requests);
    }

    [Fact]
    public void Properties_EverySetting_RoundTrips() => WidgetAssert.RoundTrips<LeadAgentWidget>(w =>
    {
        w.Agent = new AgentRef("Planner");
        w.MaxSteps = 30;
        w.MaxTokens = 20_000;
    });

    [Fact]
    public void Descriptor_FrameAndBudgets_AreThoseOfTheDecision()
    {
        var descriptor = WidgetDescriptor.Create(typeof(LeadAgentWidget));
        PropertyDescriptor Property(string id) => descriptor.Properties.Single(property => property.Id == id);

        Assert.Equal(new FrameDescriptor("toHelpers", "fromHelpers") { CallsHelpers = true }, descriptor.Frame);
        Assert.Equal(("20", 50d, "100000"), (Property("maxSteps").Default!.ToJsonString(), Property("maxSteps").Max, Property("maxTokens").Default!.ToJsonString()));
        Assert.DoesNotContain(descriptor.Properties, property => property.Editor is Editors.Tool or Editors.Tools);
        Assert.False(descriptor.IsHelper);
        Assert.True(WidgetDescriptor.Create(typeof(HubWidget)).IsHelper);
        Assert.False(WidgetDescriptor.Create(typeof(AgentWidget)).IsHelper);
    }

    private string Result(int request) => _model.Requests[request].Messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>().Last().Result!.ToString()!;

    private sealed class Helpers(params FrameHelper[] all) : IFrameHelpers
    {
        public IReadOnlyList<FrameHelper> All => all;

        public List<(string Id, string Task)> Asked { get; } = [];

        public Func<string, string, FrameItemResult> OnAsk { get; init; } = (_, task) => new FrameItemResult(0, task, RunStatus.Succeeded, "ok");

        public Task<FrameItemResult> AskAsync(string helperId, string task, CallBudget budget, CancellationToken cancellationToken)
        {
            Asked.Add((helperId, task));
            return System.Threading.Tasks.Task.FromResult(OnAsk(helperId, task));
        }
    }
}
