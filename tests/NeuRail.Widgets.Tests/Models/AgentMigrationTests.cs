using System.Text.Json.Nodes;
using NeuRail.Core.Catalog;
using NeuRail.Core.Model;
using NeuRail.Core.Serialization;
using NeuRail.Core.Validation;
using NeuRail.TestKit;
using NeuRail.Widgets.Models;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Widgets.Tests.Models;

/// <summary>
/// Widgets that held their own model settings name an agent of the project since Iteration 10 (R10.8, DEC-172): an old
/// workflow opens with agents that hold what its widgets held, twice gives the same, and nothing is made twice.
/// </summary>
public sealed class AgentMigrationTests
{
    private static readonly IReadOnlyList<IWidgetMigration> Migrations =
        [.. new ServiceCollection().AddNeuRailWidgets(typeof(AgentWidget).Assembly).BuildServiceProvider().GetServices<IWidgetMigration>()];

    // What the assistant "Reviewer" held as its saved setup before agents.
    private static readonly AgentDefinition Reviewer = new()
    {
        Name = "Reviewer",
        Assistant = "Reviewer",
        Model = "qwen3:4b",
        Role = "critic",
        RoleDials = new Dictionary<string, string> { ["harshness"] = "5" },
        Instructions = "Cite the page.",
        Temperature = 0.1,
        MaxOutputTokens = 200,
    };

    // The upgrades to agents alone (DEC-172), without the ones to the Hub that follow them since DEC-173: the tests of
    // one step read what that step leaves.
    private static readonly IReadOnlyList<IWidgetMigration> AgentSteps = [.. Migrations.Where(migration => migration is not (AnswerToHubMigration or ChatConversationMigration or ExtractDataMigration))];

    private static ProjectReadOptions Options => new() { Migrations = Migrations, SavedSetups = [Reviewer] };

    public static TheoryData<string> Before => [.. Fixtures.BeforeIteration10, Fixtures.AgentsV1];

    [Theory]
    [MemberData(nameof(Before))]
    public void Read_AProjectFromBeforeAgents_HasOnlyWidgetsOfTheCatalog_AndASecondReadChangesNothing(string fixture)
    {
        var catalog = WidgetCatalog.FromAssemblies([typeof(AgentWidget).Assembly]);

        var read = ProjectSerializer.Read(Fixtures.Read(fixture), Options);

        Assert.All(read.Issues, issue => Assert.Equal((IssueCodes.WidgetMigrated, IssueSeverity.Info), (issue.Code, issue.Severity)));
        Assert.All(read.Project!.Workflows[0].Widgets, node => Assert.True(catalog.TryGetDescriptor(node.Type, out var descriptor) && descriptor.Version == node.Version, node.Type));
        Assert.All(
            read.Project.Workflows[0].Widgets,
            node => Assert.DoesNotContain(node.Properties ?? [], property => property.Key is "credential" or "model" or "assistant" or "systemPrompt" or "role" or "temperature" or "tools"));
        Assert.Null(AgentDefinition.ProblemOf(read.Project.Configuration!.Agents!));
        Assert.All(read.Project.Configuration.Agents!, agent => Assert.Null(agent.Problem()));
        var text = ProjectSerializer.Write(read.Project);
        var again = ProjectSerializer.Read(text, Options);
        Assert.Empty(again.Issues);
        Assert.Equal(text, ProjectSerializer.Write(again.Project!));
    }

    [Fact]
    public void Read_TheSamples_GiveTheFilesOfToday()
    {
        Assert.Equal(Fixtures.Read(Fixtures.HelloWorld), ProjectSerializer.Write(ProjectSerializer.Read(Fixtures.Read(Fixtures.BeforeIteration10[0]), Options).Project!));
        Assert.Equal(Fixtures.Read(Fixtures.DocumentSummary), ProjectSerializer.Write(ProjectSerializer.Read(Fixtures.Read(Fixtures.BeforeIteration10[1]), Options).Project!));
    }

    [Fact]
    public void Read_EveryWidgetFromBeforeAgents_MakesTheAgentsTheirSettingsDescribe()
    {
        var read = ProjectSerializer.Read(Fixtures.Read(Fixtures.AgentsV1), Options);

        var workflow = read.Project!.Workflows[0];
        var agents = read.Project.Configuration!.Agents!;
        Assert.Equal("Reviewer", read.Project.Configuration.DefaultAssistant);
        Assert.Equal(["Summariser", "Reviewer", "LLM Chat", "Chat", "Order finder", "Writer"], agents.Select(agent => agent.Name));

        // Its own connection, model, role, prompt and tuning, under the node's label.
        Assert.Equal(
            new AgentDefinition { Name = "Summariser", Assistant = "Local Ollama", Model = "llama3.2", Role = "critic", Instructions = "Be brief.", Temperature = 0.2, MaxOutputTokens = 300 },
            agents[0] with { RoleDials = null });
        Assert.Equal("4", agents[0].RoleDials!["harshness"]);

        // An assistant alone: what the assistant held, under the assistant's name; the lead, the judge and the deck name it too.
        Assert.True(agents[1].SameWorkAs(Reviewer));
        // LLM Chat is a Hub since DEC-173: an Agent card linked to it names its agent.
        Assert.Equal("Reviewer", AgentOf(workflow, "again"));
        Assert.Equal(["Reviewer", "Reviewer", "Reviewer"], new[] { "lead", "loop", "deck" }.Select(id => Text(workflow, id, id == "loop" ? "judge" : "agent")));

        // An assistant and a prompt of its own: the assistant's setup with the prompt after it, under the widget's name.
        Assert.Equal(("Reviewer", "qwen3:4b", "critic", "Cite the page.\n\nAnswer in French.", 0.1, 200), (agents[2].Assistant, agents[2].Model, agents[2].Role, agents[2].Instructions, agents[2].Temperature, agents[2].MaxOutputTokens));
        Assert.Equal("5", agents[2].RoleDials!["harshness"]);
        Assert.Equal("LLM Chat", AgentOf(workflow, "third"));

        // Chat and Extract held the same connection and model with no tuning: one agent for both, and their own settings stay.
        // Extract is Data since DEC-174: an Agent card linked to the Hub before it names its agent.
        Assert.Equal(new AgentDefinition { Name = "Chat", Assistant = "Local Ollama", Model = "llama3.2", Temperature = 0.7 }, agents[3]);
        Assert.Equal(("Chat", "Chat"), (AgentOf(workflow, "talk-hub"), AgentOf(workflow, "read-hub")));
        Assert.Contains(workflow.Links, link => link is { From: "talk-hub.hub", To: "talk.hub" });
        Assert.Equal(4, Node(workflow, "talk").Properties!["topK"]!.GetValue<int>());
        Assert.Equal(["name", "fields"], Node(workflow, "read").Properties!.Select(property => property.Key));
        Assert.Contains(workflow.Links, link => link is { From: "read-hub.hub", To: "read.hub" });

        // The Agent that ran is a Hub with its Agent card; its tools, budget, when to ask and what it is for are the agent's.
        var helper = Node(workflow, "helper");
        Assert.Equal((HubWidget.TypeId, 1, "Order finder"), (helper.Type, helper.Version, helper.Label));
        Assert.Empty(helper.Properties!);
        Assert.Equal("Order finder", AgentOf(workflow, "helper"));
        Assert.Equal(
            new AgentDefinition { Name = "Order finder", Assistant = "Local Ollama", Model = "qwen3:4b", Temperature = 0.7, Purpose = "Finds an order by its number", MaxSteps = 5, MaxTokens = 20_000, AskBeforeEveryCall = true },
            agents[4] with { Tools = null });
        Assert.Equal(["find_order", "add_note"], agents[4].Tools);
        Assert.Equal(["helper"], Assert.Single(workflow.Frames!).Widgets);
        Assert.Contains(workflow.Links, link => link is { From: "lead.toHelpers", To: "helper.brief" });

        // The lead keeps its own budget for the frame.
        Assert.Equal(["agent", "maxSteps", "maxTokens"], Node(workflow, "lead").Properties!.Select(property => property.Key));

        // An assistant the read knows no setup of becomes an agent that only names it.
        Assert.Equal(new AgentDefinition { Name = "Writer", Assistant = "Writer" }, agents[5]);
        Assert.Equal("Writer", Text(workflow, "voice", "agent"));
        Assert.Null(Node(workflow, "voice").Properties!["assistant"]);
    }

    [Fact]
    public void Apply_NoTemperatureAndNoLabel_GivesThePastDefaultUnderTheWidgetsName()
    {
        var (workflow, made, issues) = Upgrade([Node("a", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "echo" })]);

        Assert.Equal(new AgentDefinition { Name = "LLM Chat", Assistant = "Echo", Model = "echo", Temperature = 0.7 }, Assert.Single(made));
        Assert.Equal(("LLM Chat", 2), (Text(workflow, "a", "agent"), workflow.Widgets[0].Version));
        Assert.Equal(
            "Widget \"a\" was version 1 and is now version 2. Its assistant, model and role are now the agent \"LLM Chat\" of the project, which other workflows of the project can pick too.",
            Assert.Single(issues).Message);
    }

    [Fact]
    public void Apply_NamedNeitherAssistantNorModel_MakesNoAgentAndSaysToPickOne()
    {
        var (workflow, made, issues) = Upgrade([Node("a", "flowchemy.llm-chat", new() { ["temperature"] = 0.3, ["agent"] = "stray" })]);

        Assert.Empty(made);
        Assert.Empty(workflow.Widgets[0].Properties!);
        Assert.Equal(2, workflow.Widgets[0].Version);
        Assert.EndsWith("It named no assistant, so pick or make its agent.", Assert.Single(issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_SettingsNoAgentMayHold_AreBroughtIntoRangeAndTheNoteSaysSo()
    {
        var (workflow, made, issues) = Upgrade(
        [
            Node("a", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "echo", ["temperature"] = 7 }),
            Node("b", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "echo", ["systemPrompt"] = "The key is sk-abcdefghijklmnopqrstuvwx." }),
        ]);

        Assert.All(made, agent => Assert.Null(agent.Problem()));
        Assert.Equal((2d, null), (made[0].Temperature, made[1].Instructions));
        Assert.Equal(["LLM Chat", "LLM Chat 2"], workflow.Widgets.Select(node => node.Properties!["agent"]!.GetValue<string>()));
        Assert.EndsWith("were brought into range: open the agent and check it.", issues[0].Message, StringComparison.Ordinal);
        Assert.Contains("looked as if it held a secret and was left out", issues[1].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-abcdefghijklmnopqrstuvwx", string.Concat(issues.Select(issue => issue.Message + issue.Recommendation)), StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_ProjectHoldsAsManyAgentsAsItMay_UpgradesTheNodeWithoutAnAgentAndSaysSo()
    {
        var full = Enumerable.Range(0, AgentDefinition.MaxPerProject).Select(i => new AgentDefinition { Name = $"A{i}", Assistant = "Echo", Model = $"m{i}" }).ToList();

        var (workflow, made, issues) = Upgrade(
            [
                Node("a", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "echo" }),
                Node("judge", "flowchemy.repeat-until", new() { ["judge"] = "Echo" }),
            ],
            full);

        Assert.Empty(made);
        Assert.Equal((2, 0), (workflow.Widgets[0].Version, workflow.Widgets[0].Properties!.Count));
        Assert.Null(workflow.Widgets[1].Properties!["judge"]);
        Assert.All(issues, issue => Assert.EndsWith("the project holds as many agents as it may: pick one of them as its agent.", issue.Message, StringComparison.Ordinal));
        Assert.Equal(2, issues.Count);
    }

    [Fact]
    public void Apply_TwoWidgetsWithTheSameSettings_ShareOneAgent_AndDifferentOnesGetANumber()
    {
        JsonObject Same() => new() { ["credential"] = "Echo", ["model"] = "echo" };

        var (workflow, made, _) = Upgrade(
        [
            Node("a", "flowchemy.llm-chat", Same()),
            Node("b", "flowchemy.llm-chat", Same()),
            Node("c", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "echo", ["systemPrompt"] = "Be brief." }),
        ]);

        Assert.Equal(["LLM Chat", "LLM Chat 2"], made.Select(agent => agent.Name));
        Assert.Equal(["LLM Chat", "LLM Chat", "LLM Chat 2"], workflow.Widgets.Select(node => node.Properties!["agent"]!.GetValue<string>()));
    }

    [Fact]
    public void Apply_ProjectHasTheAgentAlready_NamesItAndMakesNone()
    {
        var has = new AgentDefinition { Name = "Echoer", Assistant = "echo", Model = "echo", Temperature = 0.7 };
        var taken = new AgentDefinition { Name = "llm chat", Assistant = "Other" };

        var (workflow, made, _) = Upgrade(
            [Node("a", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "echo" }), Node("b", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "other" })],
            [has, taken]);

        Assert.Equal("Echoer", Text(workflow, "a", "agent"));
        Assert.Equal("LLM Chat 2", Text(workflow, "b", "agent"));
        Assert.Equal("LLM Chat 2", Assert.Single(made).Name);
    }

    [Fact]
    public void Apply_AssistantWithARoleOnTheWidget_TakesTheWidgetsRoleAndDials()
    {
        var (_, made, _) = Upgrade(
            [Node("a", "flowchemy.llm-chat", new() { ["assistant"] = "Reviewer", ["role"] = "teacher", ["roleDials"] = new JsonObject { ["patience"] = "2" } })],
            setups: [Reviewer]);

        var agent = Assert.Single(made);
        Assert.Equal(("LLM Chat", "Reviewer", "teacher", "Cite the page."), (agent.Name, agent.Assistant, agent.Role, agent.Instructions));
        Assert.Equal(["patience"], agent.RoleDials!.Keys);
    }

    [Fact]
    public void Apply_AgentWithDefaultBudgetAndNoTools_KeepsTheAgentPlain()
    {
        var (workflow, made, _) = Upgrade(
            [Node("a", "flowchemy.agent", new() { ["assistant"] = "Reviewer", ["tools"] = new JsonArray(), ["maxSteps"] = 10, ["maxTokens"] = 50_000, ["askBefore"] = "changes" })],
            setups: [Reviewer]);

        var agent = Assert.Single(made);
        Assert.Equal((null, null, null, false), (agent.Tools, agent.MaxSteps, agent.MaxTokens, agent.AskBeforeEveryCall));
        Assert.Equal("Agent", agent.Name);

        // No formula reads the node by its old name, so it takes its new widget's name.
        Assert.Equal((AskAgentHubMigration.TypeId, null), (workflow.Widgets[0].Type, workflow.Widgets[0].Label));
    }

    [Theory]
    [InlineData("flowchemy.repeat-until", 1, "judge", "judge")]
    [InlineData("flowchemy.presentation", 2, "assistant", "agent")]
    [InlineData("flowchemy.audio-narration", 2, "assistant", "agent")]
    public void Apply_HelperThatNamedNoAssistant_NamesNoAgent(string type, int version, string from, string to)
    {
        var (workflow, made, issues) = Upgrade([Node("a", type, new() { [from] = " ", ["other"] = 1 }) with { Version = version }]);

        Assert.Empty(made);
        Assert.Equal(["other"], workflow.Widgets[0].Properties!.Select(property => property.Key));
        Assert.Null(workflow.Widgets[0].Properties![to]);
        Assert.EndsWith("it named none.", Assert.Single(issues).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Migrate_WithoutAContext_StillUpgradesTheNode()
    {
        var node = Node("a", "flowchemy.llm-chat", new() { ["credential"] = "Echo", ["model"] = "echo" });
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = [node] };

        var result = new LlmChatAgentMigration().Migrate(workflow, node);

        Assert.Equal("LLM Chat", result.Workflow.Widgets[0].Properties!["agent"]!.GetValue<string>());
    }

    private static WidgetNode Node(string id, string type, JsonObject? properties = null) =>
        new() { Id = id, Type = type, Version = 1, Position = new Position(0, 0), Properties = properties };

    private static WidgetNode Node(WorkflowDocument workflow, string id) => workflow.Widgets.Single(node => node.Id == id);

    // The agent the Agent card linked to a Hub names.
    private static string? AgentOf(WorkflowDocument workflow, string hub) =>
        Text(workflow, workflow.Links.Single(link => link.To == $"{hub}.agent").From.Split('.')[0], "agent");

    private static string? Text(WorkflowDocument workflow, string id, string property) => Node(workflow, id).Properties![property]?.GetValue<string>();

    private static (WorkflowDocument Workflow, IReadOnlyList<AgentDefinition> Made, List<ValidationIssue> Issues) Upgrade(
        WidgetNode[] widgets, IReadOnlyList<AgentDefinition>? agents = null, IReadOnlyList<AgentDefinition>? setups = null)
    {
        var issues = new List<ValidationIssue>();
        var context = new MigrationContext(agents, setups);
        var workflow = new WorkflowDocument { Id = "main", Name = "Main", Widgets = widgets };
        return (WidgetMigrations.Apply(workflow, AgentSteps, issues, context), context.Made, issues);
    }
}
