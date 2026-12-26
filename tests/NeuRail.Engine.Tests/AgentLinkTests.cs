using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Descriptors;
using NeuRail.Core.Model;
using NeuRail.Core.Runs;
using NeuRail.Engine.Tests.SampleWidgets;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static NeuRail.Engine.Tests.Workflows;

namespace NeuRail.Engine.Tests;

/// <summary>
/// An agent that reaches a step by a link (R10.9, DEC-173): an Agent card gives it to a Hub, and the Hub to the outputs
/// linked to it. What followed the agent a widget names follows this one too: the step's time and its reuse.
/// </summary>
public sealed class AgentLinkTests
{
    private static readonly WidgetCatalog Widgets = new([typeof(AgentWidget), typeof(HubWidget), typeof(HubTakerWidget), typeof(SourceWidget), typeof(AgentedWidget), typeof(KnowledgeWidget), typeof(SinkWidget)]);
    private static readonly AgentDefinition Analyst = new() { Name = "Analyst", Assistant = "Local" };
    private static readonly AgentDefinition Clerk = new() { Name = "Clerk", Assistant = "Local", Tools = ["find_order"] };

    private readonly FakeTimeProvider _time = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Of_ACardLinkedToAHubLinkedToOutputs_ReachesTheHubAndEachOutput()
    {
        var workflow = Team("Clerk", ("hub.hub", "second.hub"));

        var linked = AgentLinks.Of(workflow with { Widgets = [.. workflow.Widgets, Node("second", "test.hub-taker")] }, Widgets);

        Assert.Equal(["hub", "second", "take"], linked.Keys.Order(StringComparer.Ordinal));
        Assert.All(linked.Values, agents => Assert.Equal(new LinkedAgent("Clerk", "card", "agent"), Assert.Single(agents)));
    }

    [Fact]
    public void Of_TwoCardsOnOneHub_ReachesWithBoth_AndACardSharedByTwoHubsReachesBoth()
    {
        var workflow = Workflow(
            [Card("one", "Clerk"), Card("two", " Analyst "), Node("hub", HubWidget.TypeId), Node("other", HubWidget.TypeId), Node("take", "test.hub-taker")],
            ("one.out", "hub.agent"), ("two.out", "hub.agent"), ("one.out", "other.agent"), ("hub.hub", "take.hub"));

        var linked = AgentLinks.Of(workflow, Widgets);

        Assert.Equal([new LinkedAgent("Clerk", "one", "agent"), new LinkedAgent("Analyst", "two", "agent")], linked["hub"]);
        Assert.Equal(linked["hub"], linked["take"]);
        Assert.Equal([new LinkedAgent("Clerk", "one", "agent")], linked["other"]);
    }

    [Fact]
    public void Of_LinksThatCarryNoAgent_ReachNothing()
    {
        // An answer or a text carries no agent on; a card that names nobody gives nobody; ends that aren't there are skipped.
        var workflow = Workflow(
            [
                Card("card", "Clerk"), Card("empty", " "), Node("hub", HubWidget.TypeId), Node("take", "test.hub-taker"), Node("q", "test.source"),
                Node("named", "test.agented", new JsonObject { ["agent"] = "Clerk" }), Node("stranger", "test.unknown"),
            ],
            ("hub.answer", "take.hub"), ("q.text", "hub.brief"), ("empty.out", "hub.agent"), ("named.text", "hub.brief"),
            ("card.out", "gone.agent"), ("gone.out", "hub.agent"), ("stranger.out", "hub.agent"), ("card.nothing", "hub.agent"), ("broken", "hub.agent"));

        Assert.Empty(AgentLinks.Of(workflow, Widgets));
        Assert.Empty(AgentLinks.Of(Workflow([Card("card", "Clerk")]), Widgets));
    }

    [Fact]
    public void Of_HubsLinkedInARing_Ends()
    {
        var workflow = Workflow(
            [Card("card", "Clerk"), Node("take", "test.hub-taker"), Node("card", HubWidget.TypeId)],
            ("card.out", "take.hub"), ("card.out", "card.agent"));

        var linked = AgentLinks.Of(workflow, Widgets);

        Assert.Equal(new LinkedAgent("Clerk", "card", "agent"), Assert.Single(linked["take"]));
    }

    [Fact]
    public void WorksAt_OnlyWhereAModelIsAsked()
    {
        var answering = Team("Clerk", ("hub.answer", "q.nowhere"));
        var passing = Team("Clerk");
        WidgetDescriptor Of(string type) => Widgets.TryGetDescriptor(type, out var descriptor) ? descriptor : throw new InvalidOperationException(type);

        // A Hub asks its agent when its Answer is linked or asked for as a result, and when nothing is linked after it;
        // a Hub that only passes on what is linked asks nobody; what takes a Hub asks it; a card asks nobody.
        var last = passing with { Links = [.. passing.Links.Where(link => link.From != "hub.hub")] };
        var shown = passing with { Widgets = [.. passing.Widgets.Select(node => node.Id == "hub" ? node with { Result = new ResultSettings { Show = true } } : node)] };
        Assert.True(AgentLinks.WorksAt(answering, Find(answering, "hub"), Of(HubWidget.TypeId)));
        Assert.True(AgentLinks.WorksAt(last, Find(last, "hub"), Of(HubWidget.TypeId)));
        Assert.True(AgentLinks.WorksAt(shown, Find(shown, "hub"), Of(HubWidget.TypeId)));
        Assert.False(AgentLinks.WorksAt(passing, Find(passing, "hub"), Of(HubWidget.TypeId)));

        // Its joined table is NeuRail's own work (R10.19): giving the rows, or showing them, asks no model; with the
        // Answer taken as well, the agent works.
        var rows = last with { Links = [.. last.Links, new Link("hub.table", "q.nowhere")] };
        var rowsShown = passing with { Widgets = [.. passing.Widgets.Select(node => node.Id == "hub" ? node with { Result = new ResultSettings { Outputs = new Dictionary<string, string> { ["table"] = "Rows" } } } : node)] };
        var rowsAndAnswer = rows with { Links = [.. rows.Links, new Link("hub.answer", "q.nowhere")] };
        Assert.False(AgentLinks.WorksAt(rows, Find(rows, "hub"), Of(HubWidget.TypeId)));
        Assert.False(AgentLinks.WorksAt(rowsShown, Find(rowsShown, "hub"), Of(HubWidget.TypeId)));
        Assert.True(AgentLinks.WorksAt(rowsAndAnswer, Find(rowsAndAnswer, "hub"), Of(HubWidget.TypeId)));
        Assert.True(AgentLinks.WorksAt(passing, Find(passing, "take"), Of("test.hub-taker")));
        Assert.False(AgentLinks.WorksAt(passing, Find(passing, "card"), Of(AgentWidget.TypeId)));
        Assert.False(AgentLinks.WorksAt(passing, Find(passing, "q"), Of("test.source")));
    }

    [Fact]
    public void MayAsk_OnlyWhenALinkedAgentHasTools()
    {
        IReadOnlyList<LinkedAgent> clerk = [new("clerk ".Trim(), "card", "agent")];

        Assert.True(AgentLinks.MayAsk(clerk, [Analyst, Clerk]));
        Assert.False(AgentLinks.MayAsk([new("Analyst", "card", "agent"), new("Gone", "card", "agent")], [Analyst, Clerk]));
        Assert.False(AgentLinks.MayAsk(clerk, null));
        Assert.False(AgentLinks.MayAsk(null, [Clerk]));
        Assert.False(AgentLinks.MayAsk([], [Clerk]));
    }

    [Fact]
    public void Of_NullArguments_Throw()
    {
        var workflow = Team("Clerk");
        var descriptor = Widgets.Descriptors[0];

        Assert.Throws<ArgumentNullException>(() => AgentLinks.Of(null!, Widgets));
        Assert.Throws<ArgumentNullException>(() => AgentLinks.Of(workflow, null!));
        Assert.Throws<ArgumentNullException>(() => AgentLinks.WorksAt(null!, workflow.Widgets[0], descriptor));
        Assert.Throws<ArgumentNullException>(() => AgentLinks.WorksAt(workflow, null!, descriptor));
        Assert.Throws<ArgumentNullException>(() => AgentLinks.WorksAt(workflow, workflow.Widgets[0], null!));
    }

    [Theory]
    [InlineData("Clerk", "600 seconds")]
    [InlineData("Analyst", "5 seconds")]
    public async Task RunAsync_AgentWithToolsReachesAStepThroughAHub_TheStepHasTheTimeOfALoop(string name, string expected)
    {
        // DEC-142: a loop asks the model many times in one step. The agent is two links away here: card, Hub, output.
        var harness = new EngineHarness(new EngineOptions { WidgetTimeoutSeconds = 5, ToolLoopTimeoutSeconds = 600 }, Widgets, time: _time);
        var workflow = Team(name);
        workflow = workflow with { Widgets = [.. workflow.Widgets.Select(node => node.Id == "take" ? node with { Properties = new JsonObject { ["wait"] = true } } : node)] };
        await using var events = harness.Runner.RunAsync(workflow, EngineHarness.WorkspaceId, new RunOptions { Agents = [Analyst, Clerk] }, Token).GetAsyncEnumerator(Token);
        while (await events.MoveNextAsync() && events.Current is not WidgetStarted { WidgetId: "take" })
        {
            // Nothing to do with the events before the step starts: read on.
        }

        var next = events.MoveNextAsync().AsTask();
        _time.Advance(TimeSpan.FromSeconds(600));

        Assert.True(await next);
        Assert.Equal($"Hub Taker didn't finish within {expected}.", Assert.IsType<WidgetFailed>(events.Current).Message);
    }

    [Fact]
    public async Task RunAsync_StepAHubIsLinkedTo_IsNeverReusedFromTheCache_AndWithoutAHubItIs()
    {
        // What takes a Hub may search its knowledge and answers the Chat tab: no key holds that. With no Hub it is a step
        // like any other, and so is the Hub itself here: its Brief and its agent are in its key.
        var harness = new EngineHarness(catalog: Widgets);
        var options = new RunOptions { UseCache = true, Agents = [Analyst] };
        var alone = Workflow([Node("take", "test.hub-taker")]);

        await harness.RunAsync(Team("Analyst"), options, Token);
        var second = await harness.RunAsync(Team("Analyst"), options, Token);
        await harness.RunAsync(alone, options, Token);
        var again = await harness.RunAsync(alone, options, Token);

        var take = second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "take");
        Assert.False(take.FromCache);
        Assert.Equal("Analyst", take.Outputs.Single().Text);
        Assert.True(second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "hub").FromCache);
        Assert.True(Assert.Single(again.OfType<WidgetSucceeded>()).FromCache);
    }

    [Theory]
    [InlineData("Analyst", false, true)]
    [InlineData("Clerk", false, false)]
    [InlineData("Analyst", true, false)]
    public async Task RunAsync_AHub_IsReusedOnlyWithoutKnowledgeAndWithoutAnAgentThatHasTools(string agent, bool knowledge, bool reused)
    {
        // A tool acts each time and a store's index isn't in any key, so neither Hub is kept (DEC-173).
        var harness = new EngineHarness(catalog: Widgets);
        var options = new RunOptions { UseCache = true, Agents = [Analyst, Clerk] };
        var team = Team(agent);
        var workflow = knowledge
            ? team with { Widgets = [.. team.Widgets, Node("docs", "test.knowledge")], Links = [.. team.Links, new Link("docs.knowledge", "hub.knowledge")] }
            : team;

        await harness.RunAsync(workflow, options, Token);
        var second = await harness.RunAsync(workflow, options, Token);

        Assert.Equal(reused, second.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "hub").FromCache);
    }

    [Fact]
    public async Task RunAsync_AHubsAnswerPinnedAsText_StandsInForTheHubAndWhatFeedsIt()
    {
        // DEC-091: text pinned on the Hub's Answer is the answer; the Hub, its Brief and its Agent card don't run.
        var workflow = Workflow(
            [Node("q", "test.source", new JsonObject { ["value"] = "Summarize." }), Card("card", "Analyst"), Node("hub", HubWidget.TypeId), Node("s", "test.sink")],
            ("q.text", "hub.brief"), ("card.out", "hub.agent"), ("hub.answer", "s.text"));

        var events = await new EngineHarness(catalog: Widgets).RunAsync(
            workflow, new RunOptions { Agents = [Analyst], Pins = [new PortPin("hub", "answer", "Pinned answer")] }, Token);

        Assert.Equal(["hub", "s"], events.OfType<WidgetSucceeded>().Select(step => step.WidgetId));
        Assert.Equal(StepWhyKind.Pinned, events.OfType<WidgetSucceeded>().First().Why!.Kind);
        Assert.Equal("Pinned answer", Assert.Single(events.OfType<ResultPublished>()).Value);
    }

    [Fact]
    public async Task RunAsync_AHubWhoseLinkedAgentChanged_IsMadeAgain()
    {
        // The agent reaches the Hub by a link, and counts in its key as one the widget names would (DEC-172).
        var harness = new EngineHarness(catalog: Widgets);

        await harness.RunAsync(Team("Analyst"), new RunOptions { UseCache = true, Agents = [Analyst] }, Token);
        var same = await harness.RunAsync(Team("Analyst"), new RunOptions { UseCache = true, Agents = [Analyst] }, Token);
        var edited = await harness.RunAsync(Team("Analyst"), new RunOptions { UseCache = true, Agents = [Analyst with { Instructions = "Be brief." }] }, Token);

        Assert.True(same.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "hub").FromCache);
        Assert.False(edited.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "hub").FromCache);
    }

    [Fact]
    public async Task RunAsync_AnAgentCardsName_IsTakenAsWrittenAndNeverFilledFromAVariable()
    {
        // The checks before a run read the name as written. Were a reference filled in at run time, a harmless agent
        // named "$var:who" would pass them and Clerk, with its tools, would do the work.
        var harness = new EngineHarness(catalog: Widgets);
        var decoy = new AgentDefinition { Name = "$var:who", Assistant = "Local" };
        var options = new RunOptions { Agents = [decoy, Clerk], ProjectVariables = new Dictionary<string, string> { ["who"] = "Clerk" } };

        var events = await harness.RunAsync(Team("$var:who"), options, Token);

        Assert.Equal("$var:who", events.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "take").Outputs.Single().Text);
    }

    [Fact]
    public async Task RunAsync_OntologyOfATableLinkedAsAPointerEdited_TheHubIsMadeAgain()
    {
        // The pointer names its ontology, which says what is masked: an edit keeps the name and changes the stamp.
        var references = new Stamps { Values = { ["ontology:$onto:Sales"] = "1" } };
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(TimeProvider.System).AddWidgetService<TimeProvider>()
            .AddSingleton<IWorkspaceReferences>(references)
            .BuildServiceProvider();
        var harness = new EngineHarness(catalog: new WidgetCatalog([typeof(HubWidget), typeof(TableSourceWidget), typeof(HubTakerWidget)]), services: services);
        var workflow = Workflow(
            [Node("customers", "test.table-source", new JsonObject { ["ontology"] = "Sales" }), Node("hub", HubWidget.TypeId), Node("take", "test.hub-taker")],
            [("customers.source", "hub.tables"), ("hub.hub", "take.hub")]);
        var options = new RunOptions { UseCache = true };

        await harness.RunAsync(workflow, options, Token);
        var same = await harness.RunAsync(workflow, options, Token);
        references.Values["ontology:$onto:Sales"] = "2";
        var edited = await harness.RunAsync(workflow, options, Token);

        Assert.True(same.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "hub").FromCache);
        Assert.False(edited.OfType<WidgetSucceeded>().Single(step => step.WidgetId == "hub").FromCache);
    }

    private sealed class Stamps : IWorkspaceReferences
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlyDictionary<string, string>> GetVariablesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task<ApiKeyGrant> UseApiKeyAsync(ApiKeyUse use, CancellationToken cancellationToken) => Task.FromResult(ApiKeyGrant.Missing(use.Name));

        public Task<string?> GetSettingsStampAsync(string editor, string name, CancellationToken cancellationToken) =>
            Task.FromResult(Values.GetValueOrDefault($"{editor}:{name}"));
    }

    // question → Hub's Brief; an Agent card → Hub's Agent; Hub → an output widget.
    private static WorkflowDocument Team(string agent, params (string From, string To)[] more) => Workflow(
        [Node("q", "test.source", new JsonObject { ["value"] = "Summarize." }), Card("card", agent), Node("hub", HubWidget.TypeId), Node("take", "test.hub-taker")],
        [("q.text", "hub.brief"), ("card.out", "hub.agent"), ("hub.hub", "take.hub"), .. more]);

    private static WidgetNode Card(string id, string agent) => Node(id, AgentWidget.TypeId, new JsonObject { ["agent"] = agent }) with { Version = 2 };

    private static WidgetNode Find(WorkflowDocument workflow, string id) => workflow.Widgets.Single(node => node.Id == id);
}
